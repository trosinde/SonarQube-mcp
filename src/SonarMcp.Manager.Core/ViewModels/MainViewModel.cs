using System.Collections.ObjectModel;
using SonarMcp.Core.Instances;
using SonarMcp.Manager.Core.Mvvm;
using SonarMcp.Manager.Core.Services;

namespace SonarMcp.Manager.Core.ViewModels;

public sealed record NavItem(string Key, string Title, string Icon);

public sealed record TrayInstanceItem(string Id, string Name, Pill Status);

/// <summary>Main window: navigation, footer and the pages; also feeds the tray menu.</summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly ManagerContext _ctx;
    private NavItem _current;
    private object _page;
    private StatusLevel _overallLevel = StatusLevel.Ok;
    private string _trayStatus = "";
    private bool _autostart;

    public MainViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        ctx.Navigate = (key, arg) => ctx.Dispatcher.Post(() => Navigate(key, arg));
        Overview = new OverviewViewModel(ctx);
        Instances = new InstancesViewModel(ctx);
        Projects = new ProjectsViewModel(ctx);
        Permissions = new PermissionsViewModel(ctx);
        Clients = new ClientsViewModel(ctx);
        Log = new LogViewModel(ctx);
        Wizard = new SetupWizardViewModel(ctx, new ClientsViewModel(ctx));

        NavItems =
        [
            new("overview", "Overview", "home"),
            new("instances", "Instances & tokens", "key"),
            new("projects", "Projects", "grid"),
            new("tools", "Tools & permissions", "shield"),
            new("clients", "MCP clients", "monitor"),
            new("log", "Log", "list"),
        ];
        _current = NavItems[0];
        _page = Overview;
        NavigateCommand = new RelayCommand(p => Navigate(p as string ?? (p as NavItem)?.Key ?? "overview"));
        ToggleAutostartCommand = new RelayCommand(() => SetAutostart(!Autostart));
        StopAllCommand = new AsyncCommand(ToggleStopAsync);
        UpdateCommand = new AsyncCommand(ApplyUpdateAsync, () => ctx.Updates?.CanApply == true,
            ex => ctx.Dialogs.Error("Update", ex.Message));
        if (ctx.Updates is { } updates)
        {
            updates.PropertyChanged += (_, _) => ctx.Dispatcher.Post(() =>
            {
                OnPropertyChanged(nameof(FooterVersion));
                OnPropertyChanged(nameof(CanUpdate));
                UpdateCommand.RaiseCanExecuteChanged();
            });
        }

        ctx.ConfigurationChanged += (_, _) => ctx.Dispatcher.Post(RefreshAll);
        ctx.Host.Changed += (_, _) => ctx.Dispatcher.Post(RefreshLive);
        _autostart = ctx.Autostart.IsEnabled;
        RefreshTray();
    }

    public OverviewViewModel Overview { get; }

    public InstancesViewModel Instances { get; }

    public ProjectsViewModel Projects { get; }

    public PermissionsViewModel Permissions { get; }

    public ClientsViewModel Clients { get; }

    public LogViewModel Log { get; }

    public SetupWizardViewModel Wizard { get; }

    public IReadOnlyList<NavItem> NavItems { get; }

    public RelayCommand NavigateCommand { get; }

    public RelayCommand ToggleAutostartCommand { get; }

    /// <summary>Tray "Stop all server instances" / "Resume all server instances".</summary>
    public AsyncCommand StopAllCommand { get; }

    /// <summary>The app opens the approval window for this request id (Log row, tray, notification).</summary>
    public event EventHandler<string?>? ApprovalShowRequested;

    public NavItem Current
    {
        get => _current;
        set
        {
            if (value is not null && value != _current)
            {
                Navigate(value.Key);
            }
        }
    }

    public object Page { get => _page; private set => Set(ref _page, value); }

    public string FooterInstall => _ctx.Environment.IsInstalled ? "User installation · no admin" : "Portable · no admin";

    public string FooterVersion => $"v{_ctx.Environment.Version} · {_ctx.Updates?.StatusText ?? _ctx.UpdateStatus}";

    public AsyncCommand UpdateCommand { get; }

    public bool CanUpdate => _ctx.Updates?.CanApply == true;

    public ObservableCollection<TrayInstanceItem> TrayInstances { get; } = [];

    /// <summary>Tray icon: Ok = running, Warning = approval waiting or token soon, Error = an instance not usable.</summary>
    public StatusLevel OverallLevel { get => _overallLevel; private set => Set(ref _overallLevel, value); }

    public bool IsStopped => _ctx.Host.IsPaused;

    /// <summary>"2 clients active · 1 approval open".</summary>
    public string TrayStatus { get => _trayStatus; private set => Set(ref _trayStatus, value); }

    public int PendingCount => _ctx.Host.PendingApprovals.Count;

    public bool HasPending => PendingCount > 0;

    public string PendingMenuText => $"Show open approval ({PendingCount})";

    public string StopMenuText => _ctx.Host.IsPaused ? "Resume all server instances" : "Stop all server instances";

    public bool Autostart { get => _autostart; private set => Set(ref _autostart, value); }

    public void SetAutostart(bool enabled)
    {
        _ctx.Autostart.Set(enabled);
        Autostart = _ctx.Autostart.IsEnabled;
    }

    /// <summary>Switches pages; asks about unsaved changes on the page being left.</summary>
    public bool Navigate(string key, string? argument = null)
    {
        if (key == "approval")
        {
            ApprovalShowRequested?.Invoke(this, argument);
            return true;
        }

        if (Page == Instances && key != "instances" && !Instances.ConfirmLeave())
        {
            return false;
        }

        if (Page == Permissions && key != "tools" && !Permissions.ConfirmLeave())
        {
            return false;
        }

        // The wizard belongs to "Instances & tokens" in the navigation.
        var navKey = key == "wizard" ? "instances" : key;
        _current = NavItems.FirstOrDefault(n => n.Key == navKey) ?? NavItems[0];
        OnPropertyChanged(nameof(Current));
        Page = key switch
        {
            "instances" => Instances,
            "projects" => Projects,
            "tools" => Permissions,
            "clients" => Clients,
            "log" => Log,
            "wizard" => Wizard,
            _ => Overview,
        };

        switch (Page)
        {
            case SetupWizardViewModel w:
                w.StartNew();
                break;
            case OverviewViewModel o:
                o.Refresh();
                break;
            case InstancesViewModel i when argument is not null || !i.IsDirty:
                i.Reload(argument);
                break;
            case ProjectsViewModel p:
                p.Show(argument);
                break;
            case PermissionsViewModel t:
                _ = t.ShowAsync();
                break;
            case ClientsViewModel c:
                c.Refresh();
                break;
            case LogViewModel l:
                l.Refresh();
                break;
        }

        return true;
    }

    /// <summary>Called periodically (every 2 s) and on host events.</summary>
    /// <summary>Asks first: running servers are stopped for the update and the Manager restarts.</summary>
    private async Task ApplyUpdateAsync()
    {
        var updates = _ctx.Updates;
        if (updates is null || !updates.CanApply)
        {
            return;
        }

        if (!_ctx.Dialogs.Confirm("Update available",
                $"Install version {updates.AvailableVersion}?\n\nRunning MCP servers are stopped; AI clients lose the SonarQube tools briefly and start them again on the next call. The Manager restarts afterwards."))
        {
            return;
        }

        await updates.ApplyAsync();
        if (updates.State == UpdateState.Failed)
        {
            _ctx.Dialogs.Error("Update failed", updates.Error ?? "unknown error");
        }
    }

    public void RefreshLive()
    {
        if (Page == Overview)
        {
            Overview.Refresh();
        }
        else if (Page == Log)
        {
            Log.Refresh();
        }

        RefreshTray();
    }

    public void RefreshAll()
    {
        Overview.Refresh();
        if (!Permissions.IsDirty)
        {
            Permissions.Reload();
        }

        RefreshTray();
    }

    public void RefreshTray()
    {
        var clients = _ctx.Host.Servers.Count;
        var pending = PendingCount;
        var parts = new List<string>
        {
            _ctx.Host.IsPaused ? "servers stopped" : clients switch { 0 => "no client active", 1 => "1 client active", _ => $"{clients} clients active" },
        };
        if (pending > 0)
        {
            parts.Add(pending == 1 ? "1 approval open" : $"{pending} approvals open");
        }

        TrayStatus = string.Join(" · ", parts);

        TrayInstances.Clear();
        var worst = StatusLevel.Ok;
        foreach (var i in _ctx.SafeInstances())
        {
            var s = _ctx.StatusOf(i);
            var pill = s.Level switch
            {
                StatusLevel.Ok => new Pill("OK", StatusLevel.Ok),
                StatusLevel.Warning => new Pill("token " + s.ExpiryText, StatusLevel.Warning),
                _ => OverviewViewModel.StatusPill(s),
            };
            TrayInstances.Add(new TrayInstanceItem(i.Id, i.Name, pill));
            worst = (StatusLevel)Math.Max((int)worst, (int)s.Level);
        }

        if ((pending > 0 || _ctx.Host.IsPaused) && worst == StatusLevel.Ok)
        {
            worst = StatusLevel.Warning;
        }

        OverallLevel = worst;
        foreach (var n in new[] { nameof(PendingCount), nameof(HasPending), nameof(PendingMenuText), nameof(StopMenuText), nameof(IsStopped), nameof(FooterVersion) })
        {
            OnPropertyChanged(n);
        }
    }

    private async Task ToggleStopAsync()
    {
        if (_ctx.Host.IsPaused)
        {
            await _ctx.Host.ResumeAsync();
        }
        else
        {
            await _ctx.Host.PauseAsync();
        }

        RefreshTray();
        Overview.Refresh();
    }
}
