using System.Text.Json.Nodes;
using SonarMcp.Core.Instances;

namespace SonarMcp.Core.Tools;

internal static class SystemTools
{
    public static readonly ToolDefinition Ping = new(
        "ping",
        ToolGroup.System,
        "Checks that the SonarQube MCP server runs. Does not contact SonarQube.",
        Schema.Create().Build(),
        inv => Task.FromResult(Output.Format("pong", new JsonObject
        {
            ["server"] = "sonar-mcp",
            ["time"] = Output.Date(inv.Time.GetUtcNow()),
            ["instances"] = SafeCount(inv.Store),
        })),
        NeedsInstance: false);

    public static readonly ToolDefinition ListInstances = new(
        "sonar_list_instances",
        ToolGroup.System,
        "Lists the configured SonarQube instances with version, edition, severity model and token status. Use the names as “instance” in the other tools.",
        Schema.Create().Build(),
        inv =>
        {
            var all = inv.Store.GetAll();
            var now = inv.Time.GetUtcNow();
            var list = Output.Array(all.Select(i =>
            {
                var caps = i.Detected?.Capabilities;
                return (JsonNode)new JsonObject
                {
                    ["name"] = i.Name,
                    ["url"] = i.Url,
                    ["default"] = i.IsDefault || all.Count == 1 ? true : null,
                    ["version"] = caps?.Version,
                    ["edition"] = caps?.Edition,
                    ["severityModel"] = caps?.ModelName,
                    ["severities"] = caps is null ? null : Output.Strings(caps.Severities),
                    ["token"] = TokenStatus(inv.Store, i, now),
                    ["hiddenProjects"] = i.HiddenProjects.Count == 0 ? null : i.HiddenProjects.Count,
                };
            }));
            var summary = all.Count == 0
                ? "No SonarQube instance configured – add one in SonarQube MCP Manager (or: sonar-mcp instance add NAME URL)."
                : Output.Count(all.Count, "instance") + ": " + string.Join(", ", all.Select(i => i.Name));
            return Task.FromResult(Output.Format(summary, new JsonObject { ["instances"] = list }));
        },
        NeedsInstance: false);

    internal static string TokenStatus(InstanceStore store, Instance i, DateTimeOffset now)
    {
        if (!store.HasToken(i))
        {
            return "missing";
        }

        if (i.LastAuthFailure is not null)
        {
            return "rejected (401)";
        }

        if (i.TokenExpiresAt is { } exp)
        {
            if (exp <= now)
            {
                return "expired";
            }

            if (exp - now < TimeSpan.FromDays(7))
            {
                return $"expires {Output.Date(exp)}";
            }
        }

        return "ok";
    }

    private static int? SafeCount(InstanceStore store)
    {
        try
        {
            return store.GetAll().Count;
        }
        catch (ConfigurationException)
        {
            return null;
        }
    }
}
