using System.Text.Json.Nodes;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Permissions;
using SonarMcp.Core.Sonar;

namespace SonarMcp.Core.Tools;

public static class ToolCatalog
{
    /// <summary>All tools, in the order they are usually used; the write tools (Phase 2) last.</summary>
    public static readonly IReadOnlyList<ToolDefinition> All =
    [
        SystemTools.ListInstances,
        SystemTools.Ping,
        OverviewTools.Overview,
        OverviewTools.ListBranches,
        FindingTools.FindingsByRule,
        FindingTools.AnalyzeRule,
        FindingTools.GetFinding,
        WriteTools.Comment,
        WriteTools.SetStatus,
    ];

    public static ToolDefinition? Find(string name) => All.FirstOrDefault(t => t.Name == name);
}

public static class ToolListing
{
    /// <summary>
    /// Tools offered in tools/list. A tool blocked on every instance is left out; blocked on some
    /// instances or projects, its description names them. Schemas list the configured instance
    /// names and the severities the detected instances know.
    /// </summary>
    public static IReadOnlyList<ToolDefinition> Visible(PermissionSettings settings, IReadOnlyList<Instance> instances)
    {
        var result = new List<ToolDefinition>();
        foreach (var tool in ToolCatalog.All)
        {
            if (!tool.NeedsInstance || instances.Count == 0)
            {
                if (tool.Group == ToolGroup.System || PermissionEvaluator.Evaluate(tool, null, null, settings).Mode != PermissionMode.Blocked
                    || ProjectOverrides(tool, settings).Any(m => m != PermissionMode.Blocked))
                {
                    result.Add(tool with { InputSchema = Adapt(tool.InputSchema, instances) });
                }

                continue;
            }

            var blocked = instances.Where(i => BlockedEverywhere(tool, i, settings)).Select(i => i.Name).ToList();
            if (blocked.Count == instances.Count)
            {
                continue;
            }

            var blockedProjects = settings.Projects
                .Where(kv => instances.Any(i => kv.Key.StartsWith(i.Id + "/", StringComparison.Ordinal)))
                .Where(kv => kv.Value.Tools.TryGetValue(tool.Name, out var m) ? m == PermissionMode.Blocked : kv.Value.Groups.TryGetValue(tool.Group, out var g) && g == PermissionMode.Blocked)
                .Select(kv => kv.Key[(kv.Key.IndexOf('/') + 1)..])
                .Concat(instances.SelectMany(i => i.HiddenProjects))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var description = tool.Description;
            if (blocked.Count > 0)
            {
                description += $" Not available on instance(s): {string.Join(", ", blocked)}.";
            }

            if (blockedProjects.Count > 0)
            {
                description += $" Not available for projects: {string.Join(", ", blockedProjects)}.";
            }

            result.Add(tool with { Description = description, InputSchema = Adapt(tool.InputSchema, instances) });
        }

        return result;
    }

    /// <summary>
    /// True when no project of the instance can run the tool: blocked on tool/group/instance level
    /// and no project entry overrides it.
    /// </summary>
    public static bool BlockedEverywhere(ToolDefinition tool, Instance instance, PermissionSettings settings)
    {
        // Write tools need at least one project with the write switch on.
        if (tool.IsWrite && instance.WriteEnabledProjects.Count == 0)
        {
            return true;
        }

        if (PermissionEvaluator.Evaluate(tool, instance, null, settings).Mode != PermissionMode.Blocked)
        {
            return false;
        }

        return !settings.Projects
            .Where(kv => kv.Key.StartsWith(instance.Id + "/", StringComparison.Ordinal))
            .Any(kv => (kv.Value.Tools.TryGetValue(tool.Name, out var m) ? m : kv.Value.Groups.TryGetValue(tool.Group, out var g) ? g : PermissionMode.Blocked) != PermissionMode.Blocked);
    }

    private static IEnumerable<PermissionMode> ProjectOverrides(ToolDefinition tool, PermissionSettings settings) =>
        settings.Projects.Values.Select(v => v.Tools.TryGetValue(tool.Name, out var m) ? m : v.Groups.TryGetValue(tool.Group, out var g) ? g : PermissionMode.Blocked);

    /// <summary>Stable fingerprint to detect when list_changed must be sent.</summary>
    public static string Signature(IEnumerable<ToolDefinition> tools) =>
        string.Join("\n", tools.Select(t => t.Name + "|" + t.Description + "|" + t.InputSchema.ToJsonString()));

    internal static JsonObject Adapt(JsonObject schema, IReadOnlyList<Instance> instances)
    {
        var props = schema["properties"] as JsonObject;
        if (props is null || instances.Count == 0)
        {
            return schema;
        }

        var copy = (JsonObject)schema.DeepClone();
        props = (JsonObject)copy["properties"]!;
        if (props["instance"] is JsonObject instance)
        {
            var standard = instances.FirstOrDefault(i => i.IsDefault)?.Name ?? (instances.Count == 1 ? instances[0].Name : null);
            instance["description"] = $"SonarQube instance: {string.Join(", ", instances.Select(Describe))}." + (standard is null ? " Required: there is no default instance." : $" If omitted: {standard}.");
            instance["enum"] = new JsonArray(instances.Select(i => (JsonNode)i.Name).ToArray());
        }

        var detected = instances.Where(i => i.Detected is not null).Select(i => i.Detected!.Capabilities).ToList();
        if (props["severity"] is JsonObject severity && detected.Count == instances.Count)
        {
            var values = detected.SelectMany(c => c.Severities).Distinct().OrderBy(ServerCapabilities.GlobalRank).ToList();
            ((JsonObject)severity["items"]!)["enum"] = new JsonArray(values.Select(v => (JsonNode)v).ToArray());
            severity["description"] = "Severities to include (several allowed): " + string.Join("; ", instances.Select(i => $"{i.Name}: {string.Join(", ", i.Detected!.Capabilities.Severities)}")) + ".";
        }

        return copy;
    }

    private static string Describe(Instance i) =>
        i.Detected is { } d ? $"{i.Name} (SonarQube {d.Version}{(d.Edition is null ? "" : ", " + d.Edition)})" : i.Name;
}

public static class ServerInstructions
{
    public static string Build(IReadOnlyList<Instance> instances)
    {
        var lines = new List<string>
        {
            "SonarQube MCP server: open findings of SonarQube projects, numbers first, details on request.",
            "Workflow: sonar_overview (severity × category matrix per project) → sonar_findings_by_rule (which kinds of defects, how many) "
            + "→ sonar_analyze_rule (all findings of one rule with code, judge them together) → sonar_get_finding only when more context is needed.",
            "Categories are always Security, Reliability, Maintainability. Severities are returned as the instance names them; the field severityModel says which model (mqr or legacy). Do not convert between models.",
            "Without “projects” all projects the token can browse are used; without “branch” the main branch; only open findings.",
            "Writing (sonar_comment, sonar_set_status) – only where the user enabled it: make a dry run first, show the user the preview, then execute it with previewId. Never write without the user asking for it.",
        };

        if (instances.Count == 0)
        {
            lines.Add("No SonarQube instance is configured yet – ask the user to add one in SonarQube MCP Manager.");
        }
        else
        {
            lines.Add("Instances: " + string.Join("; ", instances.Select(i =>
            {
                var caps = i.Detected?.Capabilities;
                var text = i.Name + (i.IsDefault || instances.Count == 1 ? " (default)" : "");
                if (caps is not null)
                {
                    text += $" – SonarQube {caps.Version}{(caps.Edition is null ? "" : " " + caps.Edition)}, severities {string.Join(", ", caps.Severities)}";
                }

                return text;
            })) + ".");
        }

        return string.Join("\n", lines);
    }
}
