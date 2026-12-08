using System.Collections.ObjectModel;
using System.Globalization;
using SonarMcp.Core;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Sonar;
using SonarMcp.Manager.Core.Mvvm;
using SonarMcp.Manager.Core.Services;

namespace SonarMcp.Manager.Core.ViewModels;

/// <summary>A project in the left list: most severe open findings (red) and all open findings (grey).</summary>
public sealed class ProjectItem(SonarProject project, bool hidden) : ObservableObject
{
    private string _critical = "…";
    private string _total = "";
    private string _criticalTone = "n";

    public SonarProject Project { get; } = project;

    public string Key => Project.Key;

    public string Name => Project.Name;

    public bool IsHidden { get; } = hidden;

    public string Meta => IsHidden ? Key + " · not visible to the AI" : Key;

    public string Critical { get => _critical; set => Set(ref _critical, value); }

    public string CriticalTone { get => _criticalTone; set => Set(ref _criticalTone, value); }

    public string Total { get => _total; set => Set(ref _total, value); }
}

/// <summary>Branch or pull request selectable for the matrix.</summary>
public sealed record BranchChoice(string Text, string? Branch, string? PullRequest);

public sealed record MatrixCell(string Text, string Tone);

/// <summary>One severity row of the matrix: three categories and the total.</summary>
public sealed record MatrixRow(string Severity, IReadOnlyList<MatrixCell> Cells, bool IsTotal = false);

public sealed record BranchRow(string Name, string Type, string LastAnalysis, Pill QualityGate, string Kept);

/// <summary>Page "Projects": the matrix the AI gets from sonar_overview, per project and branch, and the branch list.</summary>
public sealed class ProjectsViewModel : ObservableObject
{
    public const string ListNote = "red = Blocker + High, grey = all open";
    public const string MatrixNote = "Open findings per severity and category, as the AI gets them from sonar_overview. Red = Blocker/High, yellow = Medium, grey = Low/Info or none.";

    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("en-US");

    private readonly ManagerContext _ctx;
    private Instance? _instance;
    private string? _instanceName;
    private ProjectItem? _selected;
    private BranchChoice? _branch;
    private string _status = "";
    private string _countText = "";
    private string _selectedMeta = "";
    private string _branchCount = "";
    private int _loadVersion;
    private bool _settingBranches;

    public ProjectsViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        RefreshCommand = new AsyncCommand(() => LoadAsync(refresh: true), onError: Fail);
        OpenInSonarCommand = new RelayCommand(OpenInSonar, () => _selected is not null && _instance is not null);
        ToggleHiddenCommand = new RelayCommand(ToggleHidden, () => _selected is not null && _instance is not null);
        ResetInstances();
    }

    public ObservableCollection<string> InstanceNames { get; } = [];

    public ObservableCollection<ProjectItem> Projects { get; } = [];

    public ObservableCollection<BranchChoice> BranchChoices { get; } = [];

    public ObservableCollection<MatrixRow> Matrix { get; } = [];

    public ObservableCollection<BranchRow> Branches { get; } = [];

    public IReadOnlyList<string> CategoryHeaders { get; } = ["Security", "Reliability", "Maintainability", "Total"];

    public AsyncCommand RefreshCommand { get; }

    public RelayCommand OpenInSonarCommand { get; }

    public RelayCommand ToggleHiddenCommand { get; }

    public string ListNoteText => ListNote;

    public string MatrixNoteText => MatrixNote;

    public string? InstanceName
    {
        get => _instanceName;
        set
        {
            if (Set(ref _instanceName, value))
            {
                _instance = _ctx.SafeInstances().FirstOrDefault(i => i.Name == value);
                _ = SafeAsync(() => LoadAsync(refresh: false));
            }
        }
    }

    public ProjectItem? Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value))
            {
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(HideButtonText));
                OpenInSonarCommand.RaiseCanExecuteChanged();
                ToggleHiddenCommand.RaiseCanExecuteChanged();
                _ = SafeAsync(LoadDetailsAsync);
            }
        }
    }

    public bool HasSelection => _selected is not null;

    public BranchChoice? Branch
    {
        get => _branch;
        set
        {
            if (Set(ref _branch, value) && !_settingBranches)
            {
                _ = SafeAsync(LoadMatrixAsync);
            }
        }
    }

    public bool HasBranchList => _instance?.Detected?.Capabilities.HasBranches == true;

    public string HideButtonText => _selected?.IsHidden == true ? "Show to the AI" : "Hide from the AI";

    /// <summary>"Loading …" or an error; empty when all is well.</summary>
    public string Status { get => _status; private set => Set(ref _status, value); }

    /// <summary>"46 projects · red = Blocker + High, grey = all open".</summary>
    public string CountText { get => _countText; private set => Set(ref _countText, value); }

    public string SelectedMeta { get => _selectedMeta; private set => Set(ref _selectedMeta, value); }

    public string BranchCount { get => _branchCount; private set => Set(ref _branchCount, value); }

    /// <summary>Called when the page is shown; selects an instance (or keeps the current one).</summary>
    public void Show(string? instanceId = null)
    {
        ResetInstances(instanceId);
    }

    private void ResetInstances(string? instanceId = null)
    {
        var instances = _ctx.SafeInstances();
        InstanceNames.Clear();
        foreach (var i in instances)
        {
            InstanceNames.Add(i.Name);
        }

        var wanted = instances.FirstOrDefault(i => i.Id == instanceId)?.Name
                     ?? (InstanceNames.Contains(_instanceName ?? "") ? _instanceName : null)
                     ?? instances.FirstOrDefault(i => i.IsDefault)?.Name
                     ?? InstanceNames.FirstOrDefault();
        if (wanted == _instanceName && wanted is not null)
        {
            _instance = instances.First(i => i.Name == wanted);
            if (Projects.Count == 0)
            {
                _ = SafeAsync(() => LoadAsync(refresh: false));
            }

            return;
        }

        InstanceName = wanted;
        if (wanted is null)
        {
            Projects.Clear();
            CountText = "";
            Status = "No instance yet – add one on “Instances & tokens”.";
        }
    }

    public async Task LoadAsync(bool refresh)
    {
        var version = ++_loadVersion;
        Projects.Clear();
        Matrix.Clear();
        Branches.Clear();
        Selected = null;
        if (_instance is not { } instance)
        {
            return;
        }

        Status = "Loading projects …";
        var projects = await _ctx.Projects.LoadAsync(instance, refresh);
        if (version != _loadVersion)
        {
            return;
        }

        foreach (var p in projects)
        {
            Projects.Add(new ProjectItem(p, instance.IsHidden(p.Key)));
        }

        CountText = $"{(projects.Count == 1 ? "1 project" : $"{projects.Count} projects")} · {ListNote}";
        OnPropertyChanged(nameof(HasBranchList));
        Status = "";
        Selected = Projects.FirstOrDefault();

        if (projects.Count > 0)
        {
            var counts = await _ctx.Projects.CountsAsync(instance, projects.Select(p => p.Key).ToList());
            if (version != _loadVersion)
            {
                return;
            }

            foreach (var item in Projects)
            {
                var c = counts.GetValueOrDefault(item.Key) ?? new ProjectCounts(0, 0);
                item.Critical = Number(c.Critical);
                item.CriticalTone = c.Critical > 0 ? "r" : "n";
                item.Total = Number(c.Total);
            }
        }
    }

    private async Task LoadDetailsAsync()
    {
        Matrix.Clear();
        Branches.Clear();
        _settingBranches = true;
        BranchChoices.Clear();
        _settingBranches = false;
        if (_selected is not { } item || _instance is not { } instance)
        {
            SelectedMeta = "";
            return;
        }

        SelectedMeta = item.Key + " · last analysis " + When(item.Project.LastAnalysis);
        var (branches, prs) = await _ctx.Projects.BranchesAsync(instance, item.Key);
        if (_selected != item)
        {
            return;
        }

        _settingBranches = true;
        var main = branches.FirstOrDefault(b => b.IsMain);
        BranchChoices.Add(new BranchChoice(main is null ? "main branch" : $"{main.Name} (default)", null, null));
        foreach (var b in branches.Where(b => !b.IsMain))
        {
            BranchChoices.Add(new BranchChoice(b.Name, b.Name, null));
        }

        foreach (var pr in prs)
        {
            BranchChoices.Add(new BranchChoice($"PR #{pr.Key}", null, pr.Key));
        }

        _branch = BranchChoices[0];
        OnPropertyChanged(nameof(Branch));
        _settingBranches = false;

        foreach (var b in branches.OrderByDescending(b => b.IsMain).ThenByDescending(b => b.AnalysisDate))
        {
            Branches.Add(new BranchRow(b.Name, b.IsMain ? "main branch" : "branch", When(b.AnalysisDate), Gate(b.QualityGate),
                b.IsMain ? "always" : b.ExcludedFromPurge == true ? "protected" : "until inactive"));
        }

        foreach (var pr in prs.OrderByDescending(p => p.AnalysisDate))
        {
            var title = pr.Branch is null ? $"PR #{pr.Key}" : $"PR #{pr.Key} · {pr.Branch} → {pr.Base ?? "main"}";
            Branches.Add(new BranchRow(title, "pull request", When(pr.AnalysisDate), Gate(pr.QualityGate), "until inactive"));
        }

        BranchCount = Branches.Count.ToString(Culture);
        await LoadMatrixAsync();
    }

    private async Task LoadMatrixAsync()
    {
        if (_selected is not { } item || _instance is not { } instance)
        {
            return;
        }

        var branch = _branch;
        var matrix = await _ctx.Projects.MatrixAsync(instance, item.Key, branch?.Branch, branch?.PullRequest);
        if (_selected != item || _branch != branch)
        {
            return;
        }

        var caps = instance.Detected?.Capabilities ?? ServerCapabilities.From("10.8", null);
        Matrix.Clear();
        foreach (var row in BuildMatrix(matrix, caps))
        {
            Matrix.Add(row);
        }
    }

    /// <summary>Severities in fixed order (Blocker → Info), three categories and the total; zero cells grey.</summary>
    public static IReadOnlyList<MatrixRow> BuildMatrix(ProjectMatrix matrix, ServerCapabilities caps)
    {
        var rows = new List<MatrixRow>();
        foreach (var severity in caps.Severities)
        {
            var tone = severity is "BLOCKER" or "HIGH" or "CRITICAL" ? "r" : severity is "MEDIUM" or "MAJOR" ? "y" : "n";
            var cells = Categories.All.Select(c => matrix.Count(c, severity)).ToList();
            rows.Add(new MatrixRow(severity[..1] + severity[1..].ToLowerInvariant(),
                [.. cells.Select(n => new MatrixCell(Number(n), n == 0 ? "z" : tone)), new MatrixCell(Number(cells.Sum()), "t")]));
        }

        var totals = Categories.All.Select(matrix.CategoryTotal).ToList();
        rows.Add(new MatrixRow("Total", [.. totals.Select(n => new MatrixCell(Number(n), "t")), new MatrixCell(Number(matrix.Total), "t")], true));
        return rows;
    }

    private static string Number(long n) => n.ToString("#,0", Culture).Replace(",", " ", StringComparison.Ordinal);

    private static Pill Gate(string? status) => status switch
    {
        "OK" => new Pill("passed", StatusLevel.Ok),
        "ERROR" => new Pill("failed", StatusLevel.Error),
        "WARN" => new Pill("warning", StatusLevel.Warning),
        null or "" => new Pill("none", null),
        _ => new Pill(status.ToLowerInvariant(), null),
    };

    private string When(DateTimeOffset? t)
    {
        if (t is not { } v)
        {
            return "never";
        }

        var local = v.ToLocalTime();
        var days = _ctx.Today.DayNumber - DateOnly.FromDateTime(local.DateTime).DayNumber;
        return days switch
        {
            0 => "today " + local.ToString("HH:mm", Culture),
            1 => "yesterday",
            _ => $"{days} days ago",
        };
    }

    private void OpenInSonar()
    {
        if (_selected is { } p && _instance is { } i)
        {
            var url = $"{i.Url.TrimEnd('/')}/project/issues?id={Uri.EscapeDataString(p.Key)}&issueStatuses=OPEN%2CCONFIRMED";
            if (_branch?.Branch is { } b)
            {
                url += "&branch=" + Uri.EscapeDataString(b);
            }
            else if (_branch?.PullRequest is { } pr)
            {
                url += "&pullRequest=" + Uri.EscapeDataString(pr);
            }

            _ctx.Dialogs.OpenUrl(url);
        }
    }

    private void ToggleHidden()
    {
        if (_selected is not { } p || _instance is not { } i)
        {
            return;
        }

        try
        {
            _ctx.Instances.Update(i.Id, x =>
            {
                x.HiddenProjects.RemoveAll(k => k.Equals(p.Key, StringComparison.OrdinalIgnoreCase));
                if (!p.IsHidden)
                {
                    x.HiddenProjects.Add(p.Key);
                }
            });
        }
        catch (Exception ex) when (ex is ConfigurationException or IOException or UnauthorizedAccessException or TimeoutException)
        {
            _ctx.Dialogs.Error("Not saved", ex.Message);
            return;
        }

        _instance = _ctx.SafeInstances().FirstOrDefault(x => x.Id == i.Id);
        var index = Projects.IndexOf(p);
        var replacement = new ProjectItem(p.Project, !p.IsHidden) { Critical = p.Critical, CriticalTone = p.CriticalTone, Total = p.Total };
        Projects[index] = replacement;
        Selected = replacement;
        _ctx.NotifyConfigurationChanged();
    }

    private async Task SafeAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    private void Fail(Exception ex)
    {
        var text = ex switch
        {
            SonarApiException or SecretUnreadableException or ConfigurationException => ex.Message,
            HttpRequestException or TaskCanceledException => "SonarQube did not answer: " + ex.Message,
            _ => ex.Message,
        };
        Status = text;
    }
}
