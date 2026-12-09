using System.Text.Json;
using System.Text.Json.Nodes;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Permissions;
using SonarMcp.Core.Sonar;

namespace SonarMcp.Core.Tools;

/// <summary>Invalid or missing tool arguments; the message tells the AI what to send.</summary>
public sealed class ToolArgumentException(string message) : Exception(message);

/// <summary>The user or the configuration refused the call; nothing was sent to SonarQube.</summary>
public sealed class ToolRefusedException(string message, string auditResult, Audit.AuditOutcome outcome) : Exception(message)
{
    public string AuditResult { get; } = auditResult;

    public Audit.AuditOutcome Outcome { get; } = outcome;
}

/// <summary>Projects a call may touch after permissions were applied.</summary>
public sealed record ProjectAuthorization(IReadOnlyList<string> Allowed, IReadOnlyList<(string Project, string Reason)> Refused);

/// <summary>Context for one tool call.</summary>
public sealed class ToolInvocation
{
    public required ToolArgs Args { get; init; }

    /// <summary>Null only for tools with <see cref="ToolDefinition.NeedsInstance"/> = false.</summary>
    public SonarSession? Session { get; init; }

    public required InstanceStore Store { get; init; }

    public required TimeProvider Time { get; init; }

    public PermissionSettings Permissions { get; init; } = new();

    public CancellationToken CancellationToken { get; init; }

    /// <summary>Applies the permission modes per project (block, ask, allow). Set by the executor.</summary>
    public required Func<IReadOnlyList<string>, Task<ProjectAuthorization>> Authorize { get; init; }

    /// <summary>
    /// Write tools: applies the modes per project. With <c>null</c> details (dry run) Ask projects pass
    /// without approval and only Blocked ones drop out; with details the approval is asked for the write.
    /// </summary>
    public Func<IReadOnlyList<string>, Ipc.WriteApproval?, Task<ProjectAuthorization>> AuthorizeWrite { get; init; } =
        (_, _) => throw new InvalidOperationException("Write authorization not set.");

    /// <summary>Display name of the AI client.</summary>
    public string Client { get; init; } = "";

    /// <summary>Dry-run previews of this process.</summary>
    public Writes.PreviewStore Previews { get; init; } = new();

    /// <summary>Job records under jobs\. Null in contexts that do not write.</summary>
    public Writes.JobStore? Jobs { get; init; }

    /// <summary>Set by write tools for the audit record.</summary>
    public string? WriteStep { get; set; }

    public string? PreviewId { get; set; }

    public string? JobId { get; set; }

    public (int Done, int Skipped, int Failed)? WriteCounts { get; set; }

    /// <summary>Set by handlers for the audit record.</summary>
    public IReadOnlyList<string> Projects { get; set; } = [];

    /// <summary>Set by handlers for the audit record.</summary>
    public long? FindingCount { get; set; }

    public SonarSession Sonar => Session ?? throw new InvalidOperationException("Tool needs an instance.");

    public ServerCapabilities Capabilities => Sonar.Capabilities;
}

public sealed record ToolDefinition(
    string Name,
    ToolGroup Group,
    string Description,
    JsonObject InputSchema,
    Func<ToolInvocation, Task<string>> Handler,
    bool NeedsInstance = true)
{
    public bool IsWrite => Group.IsWrite();

    public JsonElement InputSchemaElement => JsonSerializer.SerializeToElement(InputSchema);
}

/// <summary>Typed access to tool arguments with English error messages.</summary>
public sealed class ToolArgs(IReadOnlyDictionary<string, JsonElement>? values)
{
    private readonly IReadOnlyDictionary<string, JsonElement> _values = values ?? new Dictionary<string, JsonElement>();

    public bool Has(string name) => _values.TryGetValue(name, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);

    public string? String(string name)
    {
        if (!_values.TryGetValue(name, out var v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        var s = v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
        return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    public string RequiredString(string name) =>
        String(name) is { Length: > 0 } s ? s : throw new ToolArgumentException($"Parameter “{name}” is missing.");

    public bool Bool(string name)
    {
        if (!_values.TryGetValue(name, out var v))
        {
            return false;
        }

        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.String => bool.TryParse(v.GetString(), out var b) && b,
            _ => false,
        };
    }

    public int? Int(string name)
    {
        if (!_values.TryGetValue(name, out var v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i))
        {
            return i;
        }

        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var j))
        {
            return j;
        }

        throw new ToolArgumentException($"Parameter “{name}” must be an integer.");
    }

    public int IntOr(string name, int fallback, int min = 1, int max = int.MaxValue) => Math.Clamp(Int(name) ?? fallback, min, max);

    /// <summary>A list given as JSON array or as comma-separated string.</summary>
    public IReadOnlyList<string> StringList(string name)
    {
        if (!_values.TryGetValue(name, out var v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return [];
        }

        var items = v.ValueKind switch
        {
            JsonValueKind.Array => v.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : e.GetRawText()),
            JsonValueKind.String => (v.GetString() ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            _ => throw new ToolArgumentException($"Parameter “{name}” must be a list."),
        };
        return items.Select(s => s.Trim()).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}

/// <summary>Small builder for JSON input schemas.</summary>
internal sealed class Schema
{
    private readonly JsonObject _props = new();
    private readonly JsonArray _required = new();

    public static Schema Create() => new();

    public Schema Int(string name, string description, bool required = false, int? minimum = null, int? maximum = null)
    {
        var p = new JsonObject { ["type"] = "integer", ["description"] = description };
        if (minimum is not null)
        {
            p["minimum"] = minimum;
        }

        if (maximum is not null)
        {
            p["maximum"] = maximum;
        }

        return Add(name, p, required);
    }

    public Schema Str(string name, string description, bool required = false, params string[] allowed)
    {
        var p = new JsonObject { ["type"] = "string", ["description"] = description };
        if (allowed.Length > 0)
        {
            p["enum"] = new JsonArray(allowed.Select(a => (JsonNode)a).ToArray());
        }

        return Add(name, p, required);
    }

    public Schema Bool(string name, string description) => Add(name, new JsonObject { ["type"] = "boolean", ["description"] = description }, false);

    public Schema StrArray(string name, string description, params string[] allowed)
    {
        var items = new JsonObject { ["type"] = "string" };
        if (allowed.Length > 0)
        {
            items["enum"] = new JsonArray(allowed.Select(a => (JsonNode)a).ToArray());
        }

        return Add(name, new JsonObject { ["type"] = "array", ["items"] = items, ["description"] = description }, false);
    }

    public Schema Instance() =>
        Str("instance", "Name of the SonarQube instance (see sonar_list_instances). If omitted: the default instance.");

    public Schema Projects() =>
        StrArray("projects", "Project keys or names; a single entry that matches no key exactly is used as search text. If omitted: all projects the token can browse.");

    public Schema Branch() =>
        Str("branch", "Branch name. If omitted: the main branch. See sonar_list_branches.")
        .Str("pullRequest", "Pull request ID instead of a branch.");

    public Schema Categories() =>
        StrArray("category", "Categories to include (several allowed). Legacy names are accepted: Vulnerability = Security, Bug = Reliability, Code Smell = Maintainability.", "Security", "Reliability", "Maintainability");

    public Schema Severities() =>
        StrArray("severity", "Severities to include (several allowed), as the instance names them: BLOCKER, HIGH, MEDIUM, LOW, INFO (10.8+), HIGH, MEDIUM, LOW (10.2–10.7) or BLOCKER, CRITICAL, MAJOR, MINOR, INFO (legacy).");

    public JsonObject Build()
    {
        var o = new JsonObject { ["type"] = "object", ["properties"] = _props.DeepClone() };
        if (_required.Count > 0)
        {
            o["required"] = _required.DeepClone();
        }

        return o;
    }

    private Schema Add(string name, JsonObject p, bool required)
    {
        _props[name] = p;
        if (required)
        {
            _required.Add(name);
        }

        return this;
    }
}
