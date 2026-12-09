using System.Collections.ObjectModel;
using SonarMcp.Core;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Permissions;
using SonarMcp.Core.Tools;
using SonarMcp.Manager.Core.Mvvm;

namespace SonarMcp.Manager.Core.ViewModels;

public enum PermissionLevel
{
    Group,
    Tool,
    Instance,
    Project,
}

/// <summary>One row of the "Tools &amp; permissions" tree.</summary>
public sealed class PermissionNode : ObservableObject
{
    private readonly PermissionsViewModel _owner;
    private bool _isExpanded;

    internal PermissionNode(PermissionsViewModel owner, PermissionLevel level, ToolGroup group, string? tool, Instance? instance, string? project, string title, string? note, int depth, bool isFixed = false)
    {
        _owner = owner;
        Level = level;
        Group = group;
        Tool = tool;
        Instance = instance;
        Project = project;
        Title = title;
        Note = note;
        Depth = depth;
        IsFixed = isFixed;
        ResetCommand = new RelayCommand(() => Own = null, () => Own is not null);
        ToggleCommand = new RelayCommand(() => IsExpanded = !IsExpanded, () => HasChildren);
    }

    public PermissionLevel Level { get; }

    public string LevelText => Level.ToString();

    public ToolGroup Group { get; }

    public string? Tool { get; }

    public Instance? Instance { get; }

    public string? Project { get; }

    public string Title { get; }

    /// <summary>Fixed text beside the title, e.g. "sends source code" or "Phase 2".</summary>
    public string? Note { get; }

    public int Depth { get; }

    public double IndentWidth => Depth * 22;

    /// <summary>System (always allowed): shown, not configurable.</summary>
    public bool IsFixed { get; }

    /// <summary>Comments and Status: governed by the write switch and the token's right.</summary>
    public bool IsWriteGroup => Group.IsWrite();

    /// <summary>Write switch of the project, on project rows of the write groups.</summary>
    public bool HasWriteSwitch => IsWriteGroup && Level == PermissionLevel.Project;

    public bool WriteSwitch
    {
        get => HasWriteSwitch && _owner.GetWriteSwitch(Instance!, Project!);
        set
        {
            if (HasWriteSwitch)
            {
                _owner.SetWriteSwitch(Instance!, Project!, value);
            }
        }
    }

    /// <summary>Effective result for write rows: "Ask", "Allowed", "Blocked · switch off", "Blocked · no right".</summary>
    public string? Effective => _owner.EffectiveFor(this);

    public bool IsEditable => !IsFixed;

    public string? FixedText => IsFixed ? "always allowed" : null;

    public List<PermissionNode> Children { get; } = [];

    public bool HasChildren => Children.Count > 0;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (Set(ref _isExpanded, value))
            {
                OnPropertyChanged(nameof(ExpanderGlyph));
                _owner.RebuildVisible();
            }
        }
    }

    public string ExpanderGlyph => !HasChildren ? "" : IsExpanded ? "▾" : "▸";

    public RelayCommand ResetCommand { get; }

    public RelayCommand ToggleCommand { get; }

    /// <summary>Mode set on exactly this row; null = inherited.</summary>
    public PermissionMode? Own
    {
        get => _owner.GetOwn(this);
        set
        {
            if (!IsFixed)
            {
                _owner.SetOwn(this, value);
                ResetCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public (PermissionMode Mode, ModeSource Source) Resolved => _owner.Resolve(this);

    public PermissionMode Mode => Resolved.Mode;

    /// <summary>Faded in the UI: the mode comes from a level above.</summary>
    public bool IsInherited => Own is null;

    public bool IsAllowed { get => Mode == PermissionMode.Allowed; set { if (value) { Own = PermissionMode.Allowed; } } }

    public bool IsAsk { get => Mode == PermissionMode.Ask; set { if (value) { Own = PermissionMode.Ask; } } }

    public bool IsBlocked { get => Mode == PermissionMode.Blocked; set { if (value) { Own = PermissionMode.Blocked; } } }

    public string Hint => _owner.HintFor(this);

    public bool HintIsException => Own is not null && Level != PermissionLevel.Group;

    /// <summary>Effective right² of the token: read (green), no access (red), ? (grey, not loaded).</summary>
    public Pill? Right => _owner.RightFor(this);

    public void Refresh()
    {
        foreach (var n in new[] { nameof(Own), nameof(Mode), nameof(IsInherited), nameof(IsAllowed), nameof(IsAsk), nameof(IsBlocked), nameof(Hint), nameof(HintIsException), nameof(Right), nameof(WriteSwitch), nameof(Effective) })
        {
            OnPropertyChanged(n);
        }

        ResetCommand.RaiseCanExecuteChanged();
    }
}

/// <summary>Page "Tools &amp; permissions": Group → Tool → Instance → Project.</summary>
public sealed class PermissionsViewModel : ObservableObject
{
    public const string Subtitle = "Group → tool → instance → project. The deepest level with a mode wins; the most restrictive limit always applies.";
    public const string Footnote1 = "¹ Allowed = runs at once · Ask = approval window, denied after 2 min without answer or when the Manager is not running · Blocked = rejected; blocked everywhere = not offered to the AI. Faded mode = inherited from the level above; ↺ removes an override.";
    public const string Footnote2 = "² Effective right of the token on the project: read (Browse), write (Administer Issues), read only or no access – from the last connection test. A mode can only restrict it, never extend it. Projects start with the write switch off.";

    private static readonly ToolGroup[] EditableGroups = [ToolGroup.Overview, ToolGroup.Findings, ToolGroup.Comments, ToolGroup.Status];
    private static readonly HashSet<string> SendsCode = ["sonar_analyze_rule", "sonar_get_finding"];

    private readonly ManagerContext _ctx;
    private PermissionSettings _draft = new();
    private IReadOnlyList<Instance> _instances = [];
    private readonly List<PermissionNode> _roots = [];
    private bool _isDirty;
    private bool _loading;
    private readonly Dictionary<string, HashSet<string>> _writeDraft = [];
    private int _maxWriteFindings;

    public PermissionsViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        SaveCommand = new RelayCommand(() => Save(), () => IsDirty);
        Reload();
    }

    public ObservableCollection<PermissionNode> Rows { get; } = [];

    public IReadOnlyList<PermissionNode> Roots => _roots;

    public RelayCommand SaveCommand { get; }

    /// <summary>"Max findings per job" (config.json MaxWriteFindings).</summary>
    public int MaxWriteFindings
    {
        get => _maxWriteFindings;
        set
        {
            var v = Math.Clamp(value, 1, 10_000);
            if (Set(ref _maxWriteFindings, v) && !_loading)
            {
                IsDirty = true;
            }
        }
    }

    public string SubtitleText => Subtitle;

    public string Footnote1Text => Footnote1;

    public string Footnote2Text => Footnote2;

    public bool IsDirty
    {
        get => _isDirty;
        private set
        {
            if (Set(ref _isDirty, value))
            {
                SaveCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Called when the page is shown: loads project lists not known yet, then rebuilds.</summary>
    public async Task ShowAsync()
    {
        if (!IsDirty)
        {
            Reload();
        }

        var missing = _instances.Where(i => _ctx.Projects.Known(i.Id) is null && _ctx.Instances.HasToken(i)).ToList();
        var loaded = false;
        foreach (var i in missing)
        {
            try
            {
                await _ctx.Projects.LoadAsync(i);
                loaded = true;
            }
            catch (Exception ex) when (ex is SonarMcp.Core.Sonar.SonarApiException or SecretUnreadableException or HttpRequestException or TaskCanceledException)
            {
                // Without a list the instance shows only projects that already have a mode.
            }
        }

        if (loaded && !IsDirty)
        {
            Reload();
        }
    }

    public void Reload()
    {
        _loading = true;
        _draft = _ctx.SafePermissions();
        _instances = _ctx.SafeInstances();
        _writeDraft.Clear();
        foreach (var i in _instances)
        {
            _writeDraft[i.Id] = new HashSet<string>(i.WriteEnabledProjects, StringComparer.OrdinalIgnoreCase);
        }

        MaxWriteFindings = _ctx.Settings.MaxWriteFindings;
        var expanded = AllNodes().Where(n => n.IsExpanded).Select(Key).ToHashSet();
        _roots.Clear();

        var system = new PermissionNode(this, PermissionLevel.Group, ToolGroup.System, null, null, null, "System",
            string.Join(", ", ToolCatalog.All.Where(t => t.Group == ToolGroup.System).Select(t => t.Name)), 0, isFixed: true);
        _roots.Add(system);

        foreach (var g in EditableGroups)
        {
            var tools = ToolCatalog.All.Where(t => t.Group == g).ToList();
            var note = g switch
            {
                ToolGroup.Comments => "sonar_comment · needs write switch",
                ToolGroup.Status => "sonar_set_status · needs write switch and Administer Issues",
                _ => tools.Count == 1 ? "1 tool" : $"{tools.Count} tools",
            };
            var group = new PermissionNode(this, PermissionLevel.Group, g, null, null, null, g.Display(), note, 0);
            AddInstances(group, g, null, 1);
            foreach (var t in tools)
            {
                var tool = new PermissionNode(this, PermissionLevel.Tool, g, t.Name, null, null, t.Name,
                    SendsCode.Contains(t.Name) ? "sends source code" : t.IsWrite ? "writes to SonarQube" : null, 1);
                AddInstances(tool, g, t.Name, 2);
                group.Children.Add(tool);
            }

            _roots.Add(group);
        }


        foreach (var n in AllNodes().Where(n => expanded.Contains(Key(n))))
        {
            n.IsExpanded = true;
        }

        _loading = false;
        IsDirty = false;
        RebuildVisible();
    }

    /// <summary>Projects of an instance: the token's list (when loaded) plus every project that has a mode.</summary>
    private IReadOnlyList<string> ProjectsOf(Instance i)
    {
        var prefix = i.Id + "/";
        var keys = (_ctx.Projects.Known(i.Id)?.Select(p => p.Key) ?? [])
            .Concat(_draft.Projects.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).Select(k => k[prefix.Length..]))
            .Concat(i.HiddenProjects);
        return keys.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void AddInstances(PermissionNode parent, ToolGroup g, string? tool, int depth)
    {
        foreach (var i in _instances)
        {
            var node = new PermissionNode(this, PermissionLevel.Instance, g, tool, i, null, i.Name, OverviewViewModel.HostOf(i.Url), depth);
            foreach (var p in ProjectsOf(i))
            {
                node.Children.Add(new PermissionNode(this, PermissionLevel.Project, g, tool, i, p, p, null, depth + 1));
            }

            parent.Children.Add(node);
        }
    }

    public void RebuildVisible()
    {
        if (_loading)
        {
            return;
        }

        Rows.Clear();
        void Walk(PermissionNode n)
        {
            Rows.Add(n);
            if (n.IsExpanded)
            {
                foreach (var c in n.Children)
                {
                    Walk(c);
                }
            }
        }

        foreach (var r in _roots)
        {
            Walk(r);
        }
    }

    public IEnumerable<PermissionNode> AllNodes()
    {
        var stack = new Stack<PermissionNode>(_roots);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            yield return n;
            foreach (var c in n.Children)
            {
                stack.Push(c);
            }
        }
    }

    /// <summary>Finds a row (tests, deep links).</summary>
    public PermissionNode? Find(ToolGroup group, string? tool = null, string? instanceName = null, string? project = null) =>
        AllNodes().FirstOrDefault(n => n.Group == group && n.Tool == tool
                                       && (instanceName is null ? n.Instance is null : n.Instance?.Name == instanceName)
                                       && (project is null ? n.Project is null : n.Project == project));

    internal PermissionMode? GetOwn(PermissionNode n)
    {
        if (n.IsFixed)
        {
            return null;
        }

        var slot = Slot(n, create: false);
        if (slot is null)
        {
            return null;
        }

        return n.Tool is null
            ? slot.Groups.TryGetValue(n.Group, out var g) ? g : null
            : slot.Tools.TryGetValue(n.Tool, out var t) ? t : null;
    }

    internal void SetOwn(PermissionNode n, PermissionMode? mode)
    {
        var slot = Slot(n, create: true)!;
        if (n.Tool is null)
        {
            if (mode is { } m)
            {
                slot.Groups[n.Group] = m;
            }
            else
            {
                slot.Groups.Remove(n.Group);
            }
        }
        else if (mode is { } m)
        {
            slot.Tools[n.Tool] = m;
        }
        else
        {
            slot.Tools.Remove(n.Tool);
        }

        Changed();
    }

    internal void Changed()
    {
        if (_loading)
        {
            return;
        }

        IsDirty = true;
        foreach (var n in AllNodes())
        {
            n.Refresh();
        }
    }

    internal (PermissionMode, ModeSource) Resolve(PermissionNode n)
    {
        if (n.IsFixed)
        {
            return (PermissionSettings.DefaultFor(n.Group), ModeSource.Default);
        }

        return n.Tool is null
            ? PermissionEvaluator.ResolveGroup(_draft, n.Group, n.Instance?.Id, n.Project)
            : PermissionEvaluator.Resolve(_draft, ToolCatalog.Find(n.Tool)!, n.Instance?.Id, n.Project);
    }

    internal string HintFor(PermissionNode n)
    {
        if (n.IsFixed)
        {
            return "not configurable";
        }

        if (n.Level == PermissionLevel.Group)
        {
            return n.IsWriteGroup ? "write" : "read";
        }

        if (n.Own is not null)
        {
            return n.Level == PermissionLevel.Project ? "exception" : "override";
        }

        return n.Resolved.Source switch
        {
            ModeSource.Tool => "as tool",
            ModeSource.InstanceGroup or ModeSource.InstanceTool => "as instance",
            ModeSource.ProjectGroup => "as project (all tools)",
            _ => "as group",
        };
    }

    internal Pill? RightFor(PermissionNode n)
    {
        if (n.Level != PermissionLevel.Project || n.Instance is not { } i || n.Project is not { } key)
        {
            return null;
        }

        if (i.IsHidden(key))
        {
            return new Pill("no access", StatusLevel.Error, "Marked not visible on the Projects page");
        }

        if (n.IsWriteGroup)
        {
            var rights = i.RightsFor(key);
            return rights switch
            {
                { Read: RightValue.No } => new Pill("no access", StatusLevel.Error, "The token cannot browse this project"),
                { Write: RightValue.Yes } => new Pill("write", StatusLevel.Ok, "The token may comment and change the status (Administer Issues)"),
                { Write: RightValue.No } => new Pill("read only", StatusLevel.Warning, "The token may comment but not change the status – Administer Issues missing"),
                { Write: RightValue.NotApplicable } => new Pill("n/a", null, "No open finding to check the right – SonarQube decides"),
                _ => new Pill("unknown", null, "Not checked yet – run the connection test on the Instances page"),
            };
        }

        return _ctx.Projects.Known(i.Id) is not { } known
            ? new Pill("?", null, "Project list not loaded yet")
            : known.Any(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                ? new Pill("read", StatusLevel.Ok, "The token can browse this project")
                : new Pill("no access", StatusLevel.Error, "The token cannot browse this project");
    }

    internal bool GetWriteSwitch(Instance i, string project) =>
        _writeDraft.TryGetValue(i.Id, out var set) && set.Contains(project);

    internal void SetWriteSwitch(Instance i, string project, bool on)
    {
        if (!_writeDraft.TryGetValue(i.Id, out var set))
        {
            _writeDraft[i.Id] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        if (on ? set.Add(project) : set.Remove(project))
        {
            Changed();
        }
    }

    /// <summary>Effective result of a write row, with the draft's modes and write switches.</summary>
    internal string? EffectiveFor(PermissionNode n)
    {
        if (!n.IsWriteGroup || n.Level != PermissionLevel.Project)
        {
            return null;
        }

        var instance = n.Instance!.Clone();
        instance.WriteEnabledProjects = [.. _writeDraft.GetValueOrDefault(instance.Id, [])];
        var tool = n.Tool is { } name ? ToolCatalog.Find(name)! : ToolCatalog.All.First(t => t.Group == n.Group);
        var d = PermissionEvaluator.Evaluate(tool, instance, n.Project, _draft);
        return d.Mode switch
        {
            PermissionMode.Blocked => d.Kind switch
            {
                PermissionBlockKind.WriteDisabled => "Blocked · switch off",
                PermissionBlockKind.NoRight => "Blocked · no right",
                PermissionBlockKind.NotVisible => "Blocked · not visible",
                _ => "Blocked",
            },
            var m => m.ToString(),
        };
    }

    public bool Save()
    {
        try
        {
            _ctx.Permissions.Save(_draft);
            foreach (var i in _instances)
            {
                var wanted = _writeDraft.GetValueOrDefault(i.Id, []);
                if (!wanted.SetEquals(i.WriteEnabledProjects))
                {
                    _ctx.Instances.Update(i.Id, x => x.WriteEnabledProjects = wanted.Order(StringComparer.OrdinalIgnoreCase).ToList());
                }
            }

            if (_ctx.Settings.MaxWriteFindings != MaxWriteFindings)
            {
                var settings = _ctx.Settings with { MaxWriteFindings = MaxWriteFindings };
                settings.Save(_ctx.Paths);
                _ctx.Settings = settings;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or ConfigurationException)
        {
            _ctx.Dialogs.Error("Saving failed", ex.Message);
            return false;
        }

        IsDirty = false;
        _ctx.NotifyConfigurationChanged();
        Reload();
        return true;
    }

    public bool ConfirmLeave()
    {
        if (!IsDirty)
        {
            return true;
        }

        return _ctx.Dialogs.AskSaveChanges("Save changed permissions?") switch
        {
            true => Save(),
            false => Discard(),
            null => false,
        };
    }

    private bool Discard()
    {
        Reload();
        return true;
    }

    private ScopeModes? Slot(PermissionNode n, bool create)
    {
        switch (n.Level)
        {
            case PermissionLevel.Project:
                var key = PermissionSettings.ProjectKey(n.Instance!.Id, n.Project!);
                return create ? _draft.ForProject(key) : _draft.Projects.GetValueOrDefault(key);
            case PermissionLevel.Instance:
                return create ? _draft.ForInstance(n.Instance!.Id) : _draft.Instances.GetValueOrDefault(n.Instance!.Id);
            default:
                // Global level is the settings object itself.
                return new ScopeModes { Groups = _draft.Groups, Tools = _draft.Tools };
        }
    }

    private static string Key(PermissionNode n) => $"{n.Level}|{n.Group}|{n.Tool}|{n.Instance?.Id}|{n.Project}";
}
