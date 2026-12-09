using System.Text.Json;
using System.Text.Json.Serialization;
using SonarMcp.Core.Infrastructure;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Tools;

namespace SonarMcp.Core.Permissions;

/// <summary>Order matters: a higher value is more restrictive.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PermissionMode>))]
public enum PermissionMode
{
    /// <summary>Allowed – runs immediately.</summary>
    Allowed = 0,

    /// <summary>Ask – needs approval per call.</summary>
    Ask = 1,

    /// <summary>Blocked – refused; when blocked everywhere not even offered to the AI.</summary>
    Blocked = 2,
}

/// <summary>Modes set on one level (an instance or a project).</summary>
public sealed class ScopeModes
{
    public Dictionary<ToolGroup, PermissionMode> Groups { get; set; } = [];

    public Dictionary<string, PermissionMode> Tools { get; set; } = [];

    [JsonIgnore]
    public bool IsEmpty => Groups.Count == 0 && Tools.Count == 0;

    public ScopeModes Clone() => new() { Groups = new(Groups), Tools = new(Tools) };
}

/// <summary>Where a mode came from – for hints in the Manager and messages.</summary>
public enum ModeSource
{
    Default,
    Group,
    Tool,
    InstanceGroup,
    InstanceTool,
    ProjectGroup,
    ProjectTool,
}

/// <summary>Content of permissions.json: four levels Group, Tool, Instance, Project.</summary>
public sealed class PermissionSettings
{
    public Dictionary<ToolGroup, PermissionMode> Groups { get; set; } = [];

    public Dictionary<string, PermissionMode> Tools { get; set; } = [];

    /// <summary>Instance ID → modes.</summary>
    public Dictionary<string, ScopeModes> Instances { get; set; } = [];

    /// <summary>"instanceId/projectKey" → modes.</summary>
    public Dictionary<string, ScopeModes> Projects { get; set; } = [];

    public PermissionSettings Clone() => new()
    {
        Groups = new(Groups),
        Tools = new(Tools),
        Instances = Instances.ToDictionary(kv => kv.Key, kv => kv.Value.Clone()),
        Projects = Projects.ToDictionary(kv => kv.Key, kv => kv.Value.Clone()),
    };

    public ScopeModes ForInstance(string id) => Instances.TryGetValue(id, out var m) ? m : Instances[id] = new ScopeModes();

    public ScopeModes ForProject(string key) => Projects.TryGetValue(key, out var m) ? m : Projects[key] = new ScopeModes();

    public static string ProjectKey(string instanceId, string projectKey) => instanceId + "/" + projectKey;

    /// <summary>Read groups Allowed, write groups Ask; a group missing in a saved file gets this default too.</summary>
    public static PermissionMode DefaultFor(ToolGroup group) =>
        group.IsWrite() ? PermissionMode.Ask : PermissionMode.Allowed;
}

/// <param name="Reason">Text for blocked or ask decisions, null when allowed.</param>
public sealed record PermissionDecision(PermissionMode Mode, string? Reason, PermissionBlockKind Kind = PermissionBlockKind.None);

public enum PermissionBlockKind
{
    None,
    Global,
    Instance,
    Project,
    WriteDisabled,
    NotVisible,

    /// <summary>The token lacks the right in SonarQube (connection test).</summary>
    NoRight,
}

public static class PermissionEvaluator
{
    /// <summary>
    /// Mode from the hierarchy: deepest set level wins – project+tool, project+group,
    /// instance+tool, instance+group, tool, group, default. System is always Allowed.
    /// </summary>
    public static (PermissionMode Mode, ModeSource Source) Resolve(PermissionSettings s, ToolDefinition tool, string? instanceId, string? projectKey)
    {
        if (tool.Group == ToolGroup.System)
        {
            return (PermissionMode.Allowed, ModeSource.Default);
        }

        if (instanceId is not null && projectKey is not null && s.Projects.TryGetValue(PermissionSettings.ProjectKey(instanceId, projectKey), out var pm))
        {
            if (pm.Tools.TryGetValue(tool.Name, out var m))
            {
                return (m, ModeSource.ProjectTool);
            }

            if (pm.Groups.TryGetValue(tool.Group, out m))
            {
                return (m, ModeSource.ProjectGroup);
            }
        }

        if (instanceId is not null && s.Instances.TryGetValue(instanceId, out var im))
        {
            if (im.Tools.TryGetValue(tool.Name, out var m))
            {
                return (m, ModeSource.InstanceTool);
            }

            if (im.Groups.TryGetValue(tool.Group, out m))
            {
                return (m, ModeSource.InstanceGroup);
            }
        }

        if (s.Tools.TryGetValue(tool.Name, out var t))
        {
            return (t, ModeSource.Tool);
        }

        return s.Groups.TryGetValue(tool.Group, out var g) ? (g, ModeSource.Group) : (PermissionSettings.DefaultFor(tool.Group), ModeSource.Default);
    }

    /// <summary>Mode of a whole group at a level (the "Group" rows of the Manager): project, instance, global, default.</summary>
    public static (PermissionMode Mode, ModeSource Source) ResolveGroup(PermissionSettings s, ToolGroup group, string? instanceId, string? projectKey)
    {
        if (group == ToolGroup.System)
        {
            return (PermissionMode.Allowed, ModeSource.Default);
        }

        if (instanceId is not null && projectKey is not null
            && s.Projects.TryGetValue(PermissionSettings.ProjectKey(instanceId, projectKey), out var pm) && pm.Groups.TryGetValue(group, out var m))
        {
            return (m, ModeSource.ProjectGroup);
        }

        if (instanceId is not null && s.Instances.TryGetValue(instanceId, out var im) && im.Groups.TryGetValue(group, out m))
        {
            return (m, ModeSource.InstanceGroup);
        }

        return s.Groups.TryGetValue(group, out var g) ? (g, ModeSource.Group) : (PermissionSettings.DefaultFor(group), ModeSource.Default);
    }

    /// <summary>
    /// Effective mode: the most restrictive of hierarchy, visibility and (for write tools) the
    /// project write switch. A mode can only restrict, never extend SonarQube's own rights.
    /// </summary>
    public static PermissionDecision Evaluate(ToolDefinition tool, Instance? instance, string? projectKey, PermissionSettings s)
    {
        if (tool.Group == ToolGroup.System)
        {
            return new(PermissionMode.Allowed, null);
        }

        var (mode, source) = Resolve(s, tool, instance?.Id, projectKey);

        if (instance is not null && projectKey is not null)
        {
            if (instance.IsHidden(projectKey))
            {
                return new(PermissionMode.Blocked, $"no access – {projectKey} is marked not visible", PermissionBlockKind.NotVisible);
            }

            var rights = instance.RightsFor(projectKey);
            if (rights.Read == RightValue.No)
            {
                return new(PermissionMode.Blocked, $"no access – the token cannot browse {projectKey}", PermissionBlockKind.NoRight);
            }

            if (tool.IsWrite && !instance.AllowsWrite(projectKey))
            {
                return new(PermissionMode.Blocked, $"Blocked for {projectKey} (write switch off)", PermissionBlockKind.WriteDisabled);
            }

            if (tool.Group == ToolGroup.Status && rights.Write == RightValue.No)
            {
                return new(PermissionMode.Blocked, $"Blocked for {projectKey} (token may not change the status – Administer Issues missing)", PermissionBlockKind.NoRight);
            }
        }

        if (mode == PermissionMode.Blocked)
        {
            return source switch
            {
                ModeSource.ProjectGroup or ModeSource.ProjectTool => new(PermissionMode.Blocked, $"Blocked for {projectKey}", PermissionBlockKind.Project),
                ModeSource.InstanceGroup or ModeSource.InstanceTool => new(PermissionMode.Blocked, $"Blocked for instance {instance!.Name}", PermissionBlockKind.Instance),
                _ => new(PermissionMode.Blocked, "Tool blocked", PermissionBlockKind.Global),
            };
        }

        return mode == PermissionMode.Ask
            ? new(PermissionMode.Ask, "Approval required")
            : new(PermissionMode.Allowed, null);
    }
}

/// <summary>Reads and writes permissions.json; re-reads when the file changed.</summary>
public sealed class PermissionStore(AppPaths paths)
{
    private readonly object _gate = new();
    private PermissionSettings _cache = new();
    private (DateTime, long)? _stamp;

    public string FilePath => paths.PermissionsFile;

    public PermissionSettings Get()
    {
        lock (_gate)
        {
            var fi = new FileInfo(FilePath);
            (DateTime, long)? stamp = fi.Exists ? (fi.LastWriteTimeUtc, fi.Length) : null;
            if (stamp != _stamp)
            {
                _cache = Read();
                _stamp = stamp;
            }

            return _cache.Clone();
        }
    }

    public void Save(PermissionSettings settings)
    {
        FileUtil.WithMutex($@"Local\SonarMcp-permissions-{paths.RootHash}", () =>
        {
            lock (_gate)
            {
                var clean = settings.Clone();
                clean.Groups.Remove(ToolGroup.System);
                foreach (var key in clean.Instances.Where(kv => kv.Value.IsEmpty).Select(kv => kv.Key).ToList())
                {
                    clean.Instances.Remove(key);
                }

                foreach (var key in clean.Projects.Where(kv => kv.Value.IsEmpty).Select(kv => kv.Key).ToList())
                {
                    clean.Projects.Remove(key);
                }

                paths.EnsureCreated();
                FileUtil.WriteAllTextAtomic(FilePath, JsonSerializer.Serialize(clean, Json.File));
                _stamp = null;
            }
        });
    }

    public void Update(Action<PermissionSettings> change)
    {
        var s = Get();
        change(s);
        Save(s);
    }

    private PermissionSettings Read()
    {
        if (!File.Exists(FilePath))
        {
            return new PermissionSettings();
        }

        try
        {
            return JsonSerializer.Deserialize<PermissionSettings>(File.ReadAllText(FilePath), Json.File) ?? new();
        }
        catch (JsonException ex)
        {
            throw new ConfigurationException($"permissions.json is invalid: {ex.Message}", ex);
        }
    }
}
