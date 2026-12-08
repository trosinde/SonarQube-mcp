using System.Collections.ObjectModel;
using SonarMcp.Core.Audit;
using SonarMcp.Core.Instances;
using SonarMcp.Manager.Core.Clients;
using SonarMcp.Manager.Core.Mvvm;

namespace SonarMcp.Manager.Core.ViewModels;

/// <summary>One line of the "Instances" table.</summary>
public sealed record OverviewInstanceRow(
    string Id,
    string Name,
    string Host,
    string Version,
    Pill Expiry,
    string Projects,
    IReadOnlyList<FeaturePill> Features,
    Pill Status);

public sealed record ClientRow(ClientKind Kind, string Name, string Detail, Pill Status);

/// <summary>An active AI session (one sonar-mcp.exe).</summary>
public sealed record SessionRow(string Client, string ProcessId, string Since, string LastCall);

/// <summary>Page "Overview".</summary>
public sealed class OverviewViewModel : ObservableObject
{
    public const string FeaturesNote = "¹ Detected at the connection test from version and edition: green = available, grey = not available on this instance – the AI does not see tools or values that no instance supports.";

    private readonly ManagerContext _ctx;
    private string _serverStatus = "";
    private Pill _serverPill = new("", null);
    private string _pauseButtonText = "Stop";
    private string _instancesText = "";
    private string _instancesHint = "";
    private StatusLevel? _instancesHintLevel;
    private int _callsToday;
    private string _cacheText = "";
    private int _errors24h;
    private string _errorsHint = "";
    private int _pendingCount;
    private string _pendingHint = "";

    public OverviewViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        RestartCommand = new AsyncCommand(RestartAsync);
        PauseCommand = new AsyncCommand(TogglePauseAsync);
        AddInstanceCommand = new RelayCommand(() => _ctx.Navigate("wizard", null));
        ManageCommand = new RelayCommand(p => _ctx.Navigate("instances", (p as OverviewInstanceRow)?.Id));
        ConnectCommand = new RelayCommand(() => _ctx.Navigate("clients", null));
        Refresh();
    }

    public ObservableCollection<OverviewInstanceRow> Instances { get; } = [];

    public ObservableCollection<ClientRow> Clients { get; } = [];

    public ObservableCollection<SessionRow> Sessions { get; } = [];

    public AsyncCommand RestartCommand { get; }

    public AsyncCommand PauseCommand { get; }

    public RelayCommand AddInstanceCommand { get; }

    public RelayCommand ManageCommand { get; }

    public RelayCommand ConnectCommand { get; }

    public string FeaturesNoteText => FeaturesNote;

    public string ServerStatus { get => _serverStatus; private set => Set(ref _serverStatus, value); }

    public Pill ServerPill { get => _serverPill; private set => Set(ref _serverPill, value); }

    public string ServerDetail => "stdio · approvals via named pipe (this user only) · read-only tools";

    public string PauseButtonText { get => _pauseButtonText; private set => Set(ref _pauseButtonText, value); }

    public bool HasSessions => Sessions.Count > 0;

    /// <summary>"2 · 48 projects".</summary>
    public string InstancesText { get => _instancesText; private set => Set(ref _instancesText, value); }

    public string InstancesHint { get => _instancesHint; private set => Set(ref _instancesHint, value); }

    public StatusLevel? InstancesHintLevel { get => _instancesHintLevel; private set => Set(ref _instancesHintLevel, value); }

    public int CallsToday { get => _callsToday; private set => Set(ref _callsToday, value); }

    /// <summary>"62 % from cache".</summary>
    public string CacheText { get => _cacheText; private set => Set(ref _cacheText, value); }

    public int Errors24h { get => _errors24h; private set => Set(ref _errors24h, value); }

    public string ErrorsHint { get => _errorsHint; private set => Set(ref _errorsHint, value); }

    public int PendingCount { get => _pendingCount; private set => Set(ref _pendingCount, value); }

    public string PendingHint { get => _pendingHint; private set => Set(ref _pendingHint, value); }

    public void Refresh()
    {
        var now = _ctx.Time.GetUtcNow();
        var servers = _ctx.Host.Servers;

        ServerStatus = _ctx.Host.IsPaused ? "MCP server stopped" : "MCP server running";
        ServerPill = new Pill(_ctx.Host.IsPaused ? "stopped" : "running", _ctx.Host.IsPaused ? StatusLevel.Warning : StatusLevel.Ok);
        PauseButtonText = _ctx.Host.IsPaused ? "Resume" : "Stop";

        var instances = _ctx.SafeInstances();
        Instances.Clear();
        var projectTotal = 0;
        foreach (var i in instances)
        {
            var s = _ctx.StatusOf(i);
            var known = _ctx.Projects.Known(i.Id);
            projectTotal += known?.Count(p => !i.IsHidden(p.Key)) ?? 0;
            Instances.Add(new OverviewInstanceRow(
                i.Id,
                i.Name,
                HostOf(i.Url),
                VersionText(i),
                ExpiryPill(i, s),
                known is null ? "–" : known.Count(p => !i.IsHidden(p.Key)).ToString(System.Globalization.CultureInfo.InvariantCulture),
                FeaturePill.For(i.Detected?.Capabilities),
                StatusPill(s)));
        }

        InstancesText = instances.Count == 0 ? "0" : projectTotal == 0 ? $"{instances.Count}" : $"{instances.Count} · {projectTotal} projects";
        var broken = instances.Count(i => _ctx.StatusOf(i).Level == StatusLevel.Error);
        var soon = instances.Count(i => _ctx.StatusOf(i).Level == StatusLevel.Warning);
        (InstancesHint, InstancesHintLevel) = (broken, soon) switch
        {
            ( > 0, _) => (broken == 1 ? "1 instance not usable" : $"{broken} instances not usable", StatusLevel.Error),
            (_, > 0) => (soon == 1 ? "1 token expires soon" : $"{soon} tokens expire soon", StatusLevel.Warning),
            _ when instances.Count == 0 => ("no instance yet", (StatusLevel?)null),
            _ => ("all tokens valid", StatusLevel.Ok),
        };

        var records = LogViewModel.Collapse(_ctx.Audit.Read(now.AddHours(-24), now.AddMinutes(1)));
        var todays = records.Where(r => DateOnly.FromDateTime(r.Time.ToLocalTime().DateTime) == _ctx.Today && r.Outcome != AuditOutcome.Pending).ToList();
        CallsToday = todays.Count;
        CacheText = todays.Count == 0 ? "no call yet" : $"{todays.Count(r => r.CacheHit) * 100 / todays.Count} % from cache";
        var errors = records.Where(r => r.Outcome == AuditOutcome.Error).ToList();
        Errors24h = errors.Count;
        ErrorsHint = errors.Count == 0 ? "none" : errors[0].Result;

        var pending = _ctx.Host.PendingApprovals;
        PendingCount = pending.Count;
        PendingHint = pending.Count == 0 ? "none" : $"check {pending[0].Tool}";

        Sessions.Clear();
        foreach (var s in servers)
        {
            Sessions.Add(new SessionRow(s.ClientName, s.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                RelativeTime.Since(s.ConnectedAt, now).Replace(" ago", ""), RelativeTime.Since(s.LastCall, now)));
        }

        OnPropertyChanged(nameof(HasSessions));

        Clients.Clear();
        foreach (var state in _ctx.Clients.DetectAll())
        {
            Clients.Add(ClientRowFor(state, servers, records, now));
        }
    }

    internal static ClientRow ClientRowFor(ClientState state, IReadOnlyList<Ipc.ServerProcess> servers, IReadOnlyList<AuditRecord> recent, DateTimeOffset now)
    {
        var active = servers.Where(s => ClientSetupService.Matches(state.Kind, s.ClientName)).ToList();
        if (active.Count > 0)
        {
            var last = active.Max(s => s.LastCall ?? s.ConnectedAt);
            var sessions = active.Count == 1 ? "1 session" : $"{active.Count} sessions";
            return new ClientRow(state.Kind, state.Name, $"{sessions} · {RelativeTime.Since(last, now)}", new Pill("active", StatusLevel.Ok));
        }

        if (state.Problem is not null)
        {
            return new ClientRow(state.Kind, state.Name, "config file faulty", new Pill("check", StatusLevel.Error, state.Problem));
        }

        var seen = recent.Any(r => ClientSetupService.Matches(state.Kind, r.Client));
        return state.IsConfigured || seen
            ? new ClientRow(state.Kind, state.Name, "set up · not connected", new Pill("set up", StatusLevel.Ok))
            : new ClientRow(state.Kind, state.Name, "not set up", new Pill("not set up", null));
    }

    public static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Authority : url;

    public static string VersionText(Instance i) => i.Detected is { } d
        ? $"{ShortVersion(d.Version)} · {EditionName(d.Edition)}"
        : "not tested yet";

    /// <summary>"2025.1.0.102418" → "2025.1".</summary>
    public static string ShortVersion(string version)
    {
        var parts = version.Split('.');
        return parts.Length >= 2 ? $"{parts[0]}.{parts[1]}" : version;
    }

    public static string EditionName(string? edition) => edition switch
    {
        null or "" => "edition unknown",
        "datacenter" => "Data Center",
        _ => char.ToUpperInvariant(edition[0]) + edition[1..],
    };

    public static Pill ExpiryPill(Instance i, InstanceStatus s) =>
        i.TokenExpiresAt is null ? new Pill("no expiry", null) : new Pill(s.ExpiryText, s.ExpiryText == "expired" ? StatusLevel.Error : s.Level == StatusLevel.Warning ? StatusLevel.Warning : StatusLevel.Ok);

    public static Pill StatusPill(InstanceStatus s) => s.Level switch
    {
        StatusLevel.Ok => new Pill("OK", StatusLevel.Ok),
        StatusLevel.Warning => new Pill("renew token", StatusLevel.Warning),
        _ => new Pill(s.StatusText == "401" ? "401 token rejected" : s.StatusText, StatusLevel.Error),
    };

    private async Task RestartAsync()
    {
        await _ctx.Host.ReloadAsync();
        Refresh();
    }

    private async Task TogglePauseAsync()
    {
        if (_ctx.Host.IsPaused)
        {
            await _ctx.Host.ResumeAsync();
        }
        else
        {
            await _ctx.Host.PauseAsync();
        }

        Refresh();
    }
}
