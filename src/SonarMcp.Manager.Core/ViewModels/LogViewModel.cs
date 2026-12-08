using System.Collections.ObjectModel;
using System.Globalization;
using SonarMcp.Core.Audit;
using SonarMcp.Core.Instances;
using SonarMcp.Manager.Core.Mvvm;

namespace SonarMcp.Manager.Core.ViewModels;

public sealed record LogRow(AuditRecord Record, string Time, string Client, string Tool, string Scope, string Findings, string Duration, Pill Result)
{
    public string? RequestId => Record.RequestId;

    public bool IsPending => Record.Outcome == AuditOutcome.Pending;
}

/// <summary>Page "Log": every tool call of the last 30 days, metadata only.</summary>
public sealed class LogViewModel : ObservableObject
{
    public const string AllClients = "All clients";
    public const string AllInstances = "All instances";
    public const string AllResults = "All results";
    public const string PrivacyNote = "Every tool call, kept 30 days. No tokens, no code, no comment texts.";

    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("en-US");

    private readonly ManagerContext _ctx;
    private IReadOnlyList<AuditRecord> _all = [];
    private string _period = "Today";
    private string _clientFilter = AllClients;
    private string _instanceFilter = AllInstances;
    private string _resultFilter = AllResults;
    private string _summary = "";
    private LogRow? _selectedRow;

    public LogViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        ExportCommand = new RelayCommand(Export);
        OpenFolderCommand = new RelayCommand(() => _ctx.Dialogs.OpenFolder(_ctx.Paths.LogsDirectory));
        ClearCacheCommand = new AsyncCommand(ClearCacheAsync, onError: ex => _ctx.Dialogs.Error("Clear cache", ex.Message));
        Refresh();
    }

    public static IReadOnlyList<string> Periods { get; } = ["Today", "7 days", "30 days"];

    public static IReadOnlyList<string> ResultFilters { get; } = [AllResults, "Errors", "Denied / blocked", "Waiting"];

    public ObservableCollection<string> ClientFilters { get; } = [AllClients];

    public ObservableCollection<string> InstanceFilters { get; } = [AllInstances];

    public ObservableCollection<LogRow> Rows { get; } = [];

    public RelayCommand ExportCommand { get; }

    public RelayCommand OpenFolderCommand { get; }

    public AsyncCommand ClearCacheCommand { get; }

    public string PrivacyText => PrivacyNote;

    public string Period { get => _period; set { if (Set(ref _period, value ?? "Today")) { Apply(); } } }

    public string ClientFilter { get => _clientFilter; set { if (Set(ref _clientFilter, value ?? AllClients)) { Apply(); } } }

    public string InstanceFilter { get => _instanceFilter; set { if (Set(ref _instanceFilter, value ?? AllInstances)) { Apply(); } } }

    public string ResultFilter { get => _resultFilter; set { if (Set(ref _resultFilter, value ?? AllResults)) { Apply(); } } }

    /// <summary>"37 calls · 62 % from cache · avg. 0.6 s".</summary>
    public string Summary { get => _summary; private set => Set(ref _summary, value); }

    /// <summary>Selecting a waiting row opens its approval window.</summary>
    public LogRow? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (Set(ref _selectedRow, value) && value is { IsPending: true, RequestId: { } id }
                && _ctx.Host.PendingApprovals.Any(p => p.RequestId == id))
            {
                _ctx.Navigate("approval", id);
            }
        }
    }

    /// <summary>Most recent first; the pending and the final record of one approval shown as one row.</summary>
    public static IReadOnlyList<AuditRecord> Collapse(IEnumerable<AuditRecord> records)
    {
        var result = new List<AuditRecord>();
        var seen = new HashSet<string>();
        foreach (var r in records.OrderByDescending(r => r.Time))
        {
            if (r.RequestId is { } id && !seen.Add(id))
            {
                continue;
            }

            result.Add(r);
        }

        return result;
    }

    public void Refresh()
    {
        var now = _ctx.Time.GetUtcNow();
        _all = Collapse(_ctx.Audit.Read(now.AddDays(-30), now.AddMinutes(1)));
        AddMissing(ClientFilters, _all.Select(r => r.Client));
        AddMissing(InstanceFilters, _ctx.SafeInstances().Select(i => i.Name).Concat(_all.Select(r => r.Instance).OfType<string>()));
        Apply();
    }

    private static void AddMissing(ObservableCollection<string> target, IEnumerable<string> values)
    {
        foreach (var v in values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (!target.Contains(v, StringComparer.OrdinalIgnoreCase))
            {
                target.Add(v);
            }
        }
    }

    public IEnumerable<AuditRecord> Filtered()
    {
        var today = _ctx.Today;
        var from = Period switch
        {
            "7 days" => today.AddDays(-6),
            "30 days" => today.AddDays(-29),
            _ => today,
        };
        return _all.Where(r => DateOnly.FromDateTime(r.Time.ToLocalTime().DateTime) >= from && Matches(r));
    }

    private bool Matches(AuditRecord r)
    {
        if (ClientFilter != AllClients && !string.Equals(r.Client, ClientFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (InstanceFilter != AllInstances && !string.Equals(r.Instance, InstanceFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return ResultFilter switch
        {
            "Errors" => r.Outcome == AuditOutcome.Error,
            "Denied / blocked" => r.Outcome is AuditOutcome.Denied or AuditOutcome.Blocked,
            "Waiting" => r.Outcome == AuditOutcome.Pending,
            _ => true,
        };
    }

    private void Apply()
    {
        var rows = Filtered().ToList();
        Rows.Clear();
        foreach (var r in rows)
        {
            Rows.Add(ToRow(r, _ctx.Today));
        }

        var done = rows.Where(r => r.Outcome is AuditOutcome.Ok or AuditOutcome.Error).ToList();
        Summary = rows.Count == 0
            ? "no calls"
            : (rows.Count == 1 ? "1 call" : $"{rows.Count} calls")
              + (done.Count == 0 ? "" : $" · {done.Count(r => r.CacheHit) * 100 / done.Count} % from cache · avg. {(done.Average(r => r.DurationMs) / 1000.0).ToString("0.0", Culture)} s");
    }

    public static LogRow ToRow(AuditRecord r, DateOnly today)
    {
        var local = r.Time.ToLocalTime();
        var time = DateOnly.FromDateTime(local.DateTime) == today ? local.ToString("HH:mm:ss", Culture) : local.ToString("dd.MM. HH:mm", Culture);
        var level = r.Outcome switch
        {
            AuditOutcome.Ok => StatusLevel.Ok,
            AuditOutcome.Pending => StatusLevel.Warning,
            AuditOutcome.Error => StatusLevel.Error,
            _ => (StatusLevel?)null,
        };
        var result = r.Outcome == AuditOutcome.Ok && r.CacheHit && !r.Result.Contains("cache", StringComparison.OrdinalIgnoreCase) ? r.Result + " · cache" : r.Result;
        var duration = r.Outcome is AuditOutcome.Pending or AuditOutcome.Denied or AuditOutcome.Blocked
            ? "–"
            : (r.DurationMs / 1000.0).ToString("0.0", Culture) + " s";
        var scope = string.Join(" · ", new[] { r.Instance, r.Project }.Where(s => !string.IsNullOrEmpty(s)));
        var findings = r.Findings is { } f ? f.ToString("#,0", Culture).Replace(",", " ", StringComparison.Ordinal) : "–";
        return new LogRow(r, time, r.Client, r.Tool, scope.Length == 0 ? "–" : scope, findings, duration, new Pill(result, level));
    }

    private void Export()
    {
        var path = _ctx.Dialogs.SaveFile("Export log", $"sonar-mcp-log-{_ctx.Today:yyyyMMdd}.csv", "CSV file (*.csv)|*.csv");
        if (path is null)
        {
            return;
        }

        AuditLog.ExportCsv(Filtered().OrderBy(r => r.Time), path);
        _ctx.Dialogs.Info("Export", $"{Rows.Count} entries exported:\n{path}");
    }

    /// <summary>Deletes the rule text cache and the Manager's project lists; servers reload and drop theirs.</summary>
    private async Task ClearCacheAsync()
    {
        var dir = _ctx.Paths.RuleCacheDirectory;
        var deleted = 0;
        if (Directory.Exists(dir))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                File.Delete(file);
                deleted++;
            }
        }

        foreach (var i in _ctx.SafeInstances())
        {
            _ctx.Projects.Forget(i.Id);
        }

        await _ctx.Host.ReloadAsync();
        _ctx.Dialogs.Info("Clear cache", $"Cache cleared ({deleted} rule texts). Running servers reload their project lists and counts.");
    }
}
