using System.Collections.ObjectModel;
using SonarMcp.Core;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Sonar;
using SonarMcp.Manager.Core.Mvvm;

namespace SonarMcp.Manager.Core.ViewModels;

/// <summary>A project in step 2: ticked = visible to the AI.</summary>
public sealed class WizardProject(SonarProject project, bool visible) : ObservableObject
{
    private bool _visible = visible;

    public string Key => project.Key;

    public string Name => project.Name;

    public bool Visible { get => _visible; set => Set(ref _visible, value); }
}

/// <summary>First start and "+ Instance": 1 Instance, 2 Projects, 3 MCP clients, 4 Done.</summary>
public sealed class SetupWizardViewModel : ObservableObject
{
    public static readonly IReadOnlyList<string> StepTitles = ["Instance", "Projects", "MCP clients", "Done"];

    public const string TokenHelp = "Create a user token in SonarQube under My Account › Security. Read access (Browse) is enough for Phase 1.";
    public const string TokenStorage = "The token is stored encrypted for this Windows user and cannot be shown again.";

    private readonly ManagerContext _ctx;
    private int _step;
    private string _url = "";
    private string _name = "";
    private string _token = "";
    private DateTime? _expires;
    private bool _allowHttp;
    private string _testText = "";
    private StatusLevel? _testLevel;
    private ConnectionTestResult? _test;
    private Instance? _draft;
    private string _filter = "";

    public SetupWizardViewModel(ManagerContext ctx, ClientsViewModel clients)
    {
        _ctx = ctx;
        Clients = clients;
        TestCommand = new AsyncCommand(TestAsync, () => Step == 0, ex => Fail(ex.Message));
        NextCommand = new RelayCommand(Next, CanNext);
        BackCommand = new RelayCommand(() => Step--, () => Step is 1 or 2);
        SkipCommand = new RelayCommand(() => _ctx.Navigate("overview", null));
        AllCommand = new RelayCommand(() => SetAll(true));
        NoneCommand = new RelayCommand(() => SetAll(false));
    }

    public ClientsViewModel Clients { get; }

    public ObservableCollection<WizardProject> Projects { get; } = [];

    public ObservableCollection<WizardProject> FilteredProjects { get; } = [];

    public ObservableCollection<FeaturePill> Features { get; } = [];

    public AsyncCommand TestCommand { get; }

    public RelayCommand NextCommand { get; }

    public RelayCommand BackCommand { get; }

    public RelayCommand SkipCommand { get; }

    public RelayCommand AllCommand { get; }

    public RelayCommand NoneCommand { get; }

    public string TokenHelpText => TokenHelp;

    public string TokenStorageText => TokenStorage;

    public int Step
    {
        get => _step;
        private set
        {
            if (Set(ref _step, value))
            {
                foreach (var n in new[] { nameof(IsInstanceStep), nameof(IsProjectsStep), nameof(IsClientsStep), nameof(IsDoneStep), nameof(NextText), nameof(StepText) })
                {
                    OnPropertyChanged(n);
                }

                Refresh();
            }
        }
    }

    public string StepText => $"Step {Step + 1} of {StepTitles.Count} · {StepTitles[Step]}";

    public bool IsInstanceStep => Step == 0;

    public bool IsProjectsStep => Step == 1;

    public bool IsClientsStep => Step == 2;

    public bool IsDoneStep => Step == 3;

    public string NextText => Step switch
    {
        0 => "Next: projects",
        1 => "Next: MCP clients",
        2 => "Finish",
        _ => "Open overview",
    };

    public string Url { get => _url; set { if (Set(ref _url, value ?? "")) { Invalidate(); SuggestName(); } } }

    public string Name { get => _name; set { if (Set(ref _name, value ?? "")) { Invalidate(); } } }

    public string Token { get => _token; set { if (Set(ref _token, value ?? "")) { Invalidate(); } } }

    public DateTime? Expires { get => _expires; set => Set(ref _expires, value); }

    public bool AllowHttp { get => _allowHttp; set { if (Set(ref _allowHttp, value)) { Invalidate(); } } }

    public bool ShowHttpOption => Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    public string TestText { get => _testText; private set => Set(ref _testText, value); }

    public StatusLevel? TestLevel { get => _testLevel; private set => Set(ref _testLevel, value); }

    public bool TestPassed => _test?.Ok == true;

    public string Filter
    {
        get => _filter;
        set
        {
            if (Set(ref _filter, value ?? ""))
            {
                ApplyFilter();
            }
        }
    }

    public string ProjectsSummary => $"{Projects.Count(p => p.Visible)} of {Projects.Count} projects visible to the AI. Hidden projects are refused with “no access”; you can change this later on the Projects page.";

    public string DoneText => _draft is null ? "" : $"{_draft.Name} is ready. Restart your AI client and ask: “Show the severity matrix for all projects on {_draft.Name}.”";

    /// <summary>Starts with empty fields (first start, "+ Instance").</summary>
    public void StartNew()
    {
        _url = "";
        _name = "";
        _token = "";
        _expires = null;
        _allowHttp = false;
        _draft = null;
        Projects.Clear();
        FilteredProjects.Clear();
        Invalidate();
        OnAllPropertiesChanged();
        _step = -1;
        Step = 0;
    }

    private void SuggestName()
    {
        OnPropertyChanged(nameof(ShowHttpOption));
        if (Name.Length > 0 || !Uri.TryCreate(Url.Trim(), UriKind.Absolute, out var u))
        {
            return;
        }

        var first = u.Host.Split('.')[0].ToUpperInvariant();
        var name = new string(first.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
        var taken = _ctx.SafeInstances().Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _name = taken.Contains(name) ? name + "-2" : name;
        OnPropertyChanged(nameof(Name));
    }

    private void Invalidate()
    {
        _test = null;
        TestText = "";
        TestLevel = null;
        Features.Clear();
        OnPropertyChanged(nameof(TestPassed));
        NextCommand.RaiseCanExecuteChanged();
    }

    private Instance Draft() => new()
    {
        Id = _draft?.Id ?? Guid.NewGuid().ToString("N"),
        Name = Name.Trim(),
        Url = Url.Trim().TrimEnd('/'),
        AllowHttp = AllowHttp,
        IsDefault = _ctx.SafeInstances().Count == 0,
        TokenExpiresAt = Expires is { } d ? new DateTimeOffset(d.Date.AddHours(12)) : null,
    };

    private async Task TestAsync()
    {
        var draft = Draft();
        try
        {
            InstancesViewModel.ValidateDraft(draft);
            if (string.IsNullOrWhiteSpace(Token))
            {
                throw new ConfigurationException("Enter the user token.");
            }

            if (_ctx.SafeInstances().Any(i => i.Name.Equals(draft.Name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ConfigurationException($"An instance named “{draft.Name}” already exists.");
            }
        }
        catch (ConfigurationException ex)
        {
            Fail(ex.Message);
            return;
        }

        TestText = "Testing …";
        TestLevel = null;
        var result = await _ctx.Tester.TestAsync(draft, Token.Trim(), persist: false);
        _test = result;
        _draft = draft;
        if (!result.Ok)
        {
            Fail(result.Error ?? "Connection failed");
            return;
        }

        var caps = result.Capabilities!;
        draft.Detected = new DetectedServer(caps.Version, caps.Edition, _ctx.Time.GetUtcNow());
        TestText = $"Connection test passed · {OverviewViewModel.ShortVersion(caps.Version)} · {OverviewViewModel.EditionName(caps.Edition)} · {result.Projects.Count} projects visible";
        TestLevel = StatusLevel.Ok;
        foreach (var f in FeaturePill.For(caps))
        {
            Features.Add(f);
        }

        OnPropertyChanged(nameof(TestPassed));
        NextCommand.RaiseCanExecuteChanged();
    }

    private void Fail(string message)
    {
        TestText = message;
        TestLevel = StatusLevel.Error;
        OnPropertyChanged(nameof(TestPassed));
        NextCommand.RaiseCanExecuteChanged();
    }

    private bool CanNext() => Step != 0 || TestPassed;

    private void Next()
    {
        switch (Step)
        {
            case 0 when _test is { Ok: true } test:
                Projects.Clear();
                foreach (var p in test.Projects.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
                {
                    var item = new WizardProject(p, true);
                    item.PropertyChanged += (_, _) => OnPropertyChanged(nameof(ProjectsSummary));
                    Projects.Add(item);
                }

                ApplyFilter();
                Step = 1;
                break;
            case 1:
                if (Save())
                {
                    Step = 2;
                }

                break;
            case 2:
                Step = 3;
                break;
            case 3:
                _ctx.Navigate("overview", null);
                break;
        }
    }

    /// <summary>Stores instance, token and hidden projects; the token goes straight to DPAPI.</summary>
    private bool Save()
    {
        var draft = _draft!;
        draft.HiddenProjects = Projects.Where(p => !p.Visible).Select(p => p.Key).ToList();
        try
        {
            _ctx.Instances.Save(draft, Token.Trim());
        }
        catch (Exception ex) when (ex is ConfigurationException or IOException or UnauthorizedAccessException or PlatformNotSupportedException or TimeoutException)
        {
            _ctx.Dialogs.Error("Not saved", SecretScrubber.Scrub(ex.Message, Token));
            return false;
        }

        _token = "";
        OnPropertyChanged(nameof(Token));
        _ctx.Projects.Remember(draft.Id, _test!.Projects);
        _ctx.NotifyConfigurationChanged();
        OnPropertyChanged(nameof(DoneText));
        return true;
    }

    private void SetAll(bool visible)
    {
        foreach (var p in FilteredProjects)
        {
            p.Visible = visible;
        }
    }

    private void ApplyFilter()
    {
        FilteredProjects.Clear();
        foreach (var p in Projects.Where(p => Filter.Length == 0 || p.Name.Contains(Filter, StringComparison.OrdinalIgnoreCase) || p.Key.Contains(Filter, StringComparison.OrdinalIgnoreCase)))
        {
            FilteredProjects.Add(p);
        }

        OnPropertyChanged(nameof(ProjectsSummary));
    }

    private void Refresh()
    {
        BackCommand.RaiseCanExecuteChanged();
        NextCommand.RaiseCanExecuteChanged();
        TestCommand.RaiseCanExecuteChanged();
        if (Step == 2)
        {
            Clients.Refresh();
        }
    }
}
