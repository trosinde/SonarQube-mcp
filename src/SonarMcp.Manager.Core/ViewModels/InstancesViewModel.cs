using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using SonarMcp.Core;
using SonarMcp.Core.Instances;
using SonarMcp.Manager.Core.Mvvm;

namespace SonarMcp.Manager.Core.ViewModels;

/// <summary>Left-hand list entry of "Instances &amp; tokens".</summary>
public sealed record InstanceListItem(string Id, string Name, string Detail, Pill Status);

/// <summary>One line of the connection test result.</summary>
public sealed record TestLine(string Label, string Value, Pill? Pill = null);

/// <summary>Page "Instances &amp; tokens": edit one instance, replace its token, test the connection.</summary>
public sealed class InstancesViewModel : ObservableObject
{
    public const string TokenNote = "User token (stored encrypted, cannot be shown again)";
    public const string FeaturesNote = "¹ Read from the instance at every start and every test. Tools and values the instance cannot serve are hidden from the AI.";

    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("en-US");

    private readonly ManagerContext _ctx;
    private InstanceListItem? _selected;
    private Instance? _original;
    private string _name = "";
    private string _url = "";
    private bool _allowHttp;
    private bool _isDefault;
    private DateTime? _expires;
    private int _reminderDays = 7;
    private string _newToken = "";
    private bool _replacingToken;
    private bool _isDirty;
    private bool _loading;
    private string _testHeadline = "";
    private StatusLevel? _testLevel;

    public InstancesViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        AddCommand = new RelayCommand(() => _ctx.Navigate("wizard", null));
        SaveCommand = new RelayCommand(() => Save(), () => IsDirty && _original is not null);
        RemoveCommand = new RelayCommand(Remove, () => _original is not null);
        ReplaceTokenCommand = new RelayCommand(() => ReplacingToken = true, () => _original is not null);
        TestCommand = new AsyncCommand(TestAsync, () => _original is not null, ex => _ctx.Dialogs.Error("Connection test", ex.Message));
        ShowProjectsCommand = new RelayCommand(() => _ctx.Navigate("projects", _original?.Id), () => _original is not null);
        Reload();
    }

    public ObservableCollection<InstanceListItem> Items { get; } = [];

    public ObservableCollection<TestLine> TestLines { get; } = [];

    public ObservableCollection<FeaturePill> Features { get; } = [];

    public RelayCommand AddCommand { get; }

    public RelayCommand SaveCommand { get; }

    public RelayCommand RemoveCommand { get; }

    public RelayCommand ReplaceTokenCommand { get; }

    public AsyncCommand TestCommand { get; }

    public RelayCommand ShowProjectsCommand { get; }

    public string TokenNoteText => TokenNote;

    public string FeaturesNoteText => FeaturesNote;

    public static IReadOnlyList<int> ReminderChoices { get; } = [3, 7, 14, 30];

    public bool HasSelection => _original is not null;

    public bool IsEmpty => Items.Count == 0;

    public InstanceListItem? Selected
    {
        get => _selected;
        set
        {
            if (value == _selected || value is null && _selected is null)
            {
                return;
            }

            if (_selected is not null && !ConfirmLeave())
            {
                OnPropertyChanged(nameof(Selected));
                return;
            }

            _selected = value;
            OnPropertyChanged(nameof(Selected));
            Load(value?.Id);
        }
    }

    public string Name { get => _name; set => Edit(ref _name, value ?? ""); }

    public string Url { get => _url; set => Edit(ref _url, value ?? ""); }

    public bool AllowHttp { get => _allowHttp; set => Edit(ref _allowHttp, value); }

    public bool IsDefault { get => _isDefault; set => Edit(ref _isDefault, value); }

    public DateTime? Expires { get => _expires; set => Edit(ref _expires, value); }

    public int ReminderDays { get => _reminderDays; set => Edit(ref _reminderDays, value); }

    /// <summary>New token typed after "Replace"; never filled from the store.</summary>
    public string NewToken { get => _newToken; set => Edit(ref _newToken, value ?? ""); }

    public bool ReplacingToken
    {
        get => _replacingToken;
        set
        {
            if (Set(ref _replacingToken, value))
            {
                OnPropertyChanged(nameof(TokenPlaceholder));
            }
        }
    }

    /// <summary>Masked placeholder: "stored · ••••••••" or "no token stored".</summary>
    public string TokenPlaceholder => _original is null ? "" : _ctx.Instances.HasToken(_original) ? "stored · ••••••••••••" : "no token stored";

    public string TestHeadline { get => _testHeadline; private set => Set(ref _testHeadline, value); }

    public StatusLevel? TestLevel { get => _testLevel; private set => Set(ref _testLevel, value); }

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

    public void Reload(string? selectId = null)
    {
        var keep = selectId ?? _original?.Id;
        Items.Clear();
        foreach (var i in _ctx.SafeInstances())
        {
            Items.Add(ToItem(i));
        }

        OnPropertyChanged(nameof(IsEmpty));
        _selected = Items.FirstOrDefault(x => x.Id == keep) ?? Items.FirstOrDefault();
        OnPropertyChanged(nameof(Selected));
        Load(_selected?.Id);
    }

    private InstanceListItem ToItem(Instance i)
    {
        var known = _ctx.Projects.Known(i.Id);
        var detail = OverviewViewModel.VersionText(i) + (known is null ? "" : $" · {known.Count(p => !i.IsHidden(p.Key))} projects");
        var s = _ctx.StatusOf(i);
        var pill = s.Level switch
        {
            StatusLevel.Ok => new Pill("OK", StatusLevel.Ok),
            StatusLevel.Warning => new Pill("token " + s.ExpiryText, StatusLevel.Warning),
            _ => OverviewViewModel.StatusPill(s),
        };
        return new InstanceListItem(i.Id, i.Name, detail, pill);
    }

    private void Load(string? id)
    {
        _loading = true;
        _original = id is null ? null : _ctx.SafeInstances().FirstOrDefault(i => i.Id == id);
        var i = _original ?? new Instance();
        Name = i.Name;
        Url = i.Url;
        AllowHttp = i.AllowHttp;
        IsDefault = i.IsDefault;
        Expires = i.TokenExpiresAt?.LocalDateTime.Date;
        ReminderDays = i.ReminderDays;
        NewToken = "";
        ReplacingToken = false;
        _loading = false;
        IsDirty = false;
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(TokenPlaceholder));
        foreach (var c in new[] { SaveCommand, RemoveCommand, ReplaceTokenCommand, ShowProjectsCommand })
        {
            c.RaiseCanExecuteChanged();
        }

        TestCommand.RaiseCanExecuteChanged();
        ShowStored();
    }

    /// <summary>Test panel from the last detection, before a new test runs.</summary>
    private void ShowStored()
    {
        TestLines.Clear();
        Features.Clear();
        if (_original is not { } i)
        {
            TestHeadline = "";
            TestLevel = null;
            return;
        }

        var caps = i.Detected?.Capabilities;
        TestHeadline = i.Detected is { } d ? $"Last detected {d.DetectedAt.ToLocalTime().ToString("g", Culture)}" : "Not tested yet";
        TestLevel = i.LastAuthFailure is not null ? StatusLevel.Error : null;
        FillDetails(i, caps, _ctx.Projects.Known(i.Id)?.Count);
    }

    private void FillDetails(Instance i, SonarMcp.Core.Sonar.ServerCapabilities? caps, int? projects)
    {
        if (caps is not null)
        {
            TestLines.Add(new("Version · edition", $"{OverviewViewModel.ShortVersion(caps.Version)} · {OverviewViewModel.EditionName(caps.Edition)}"));
            TestLines.Add(new("Severity model", string.Join(" · ", caps.Severities.Select(Title))));
            TestLines.Add(new("Status transition", caps.AcceptTransition == "accept" ? "accept (10.4+)" : "won't fix (before 10.4)"));
        }

        var s = _ctx.StatusOf(i);
        TestLines.Add(new("Token expires", i.TokenExpiresAt is null ? "no expiry entered" : s.ExpiryText, OverviewViewModel.ExpiryPill(i, s)));
        if (projects is { } n)
        {
            TestLines.Add(new("Projects visible to token", n.ToString(Culture)));
        }

        TestLines.Add(new("Write right (Administer Issues)", "Phase 2", new Pill("Phase 2", null)));
        foreach (var f in FeaturePill.For(caps))
        {
            Features.Add(f);
        }
    }

    private static string Title(string severity) => severity[..1] + severity[1..].ToLowerInvariant();

    private async Task TestAsync()
    {
        if (_original is null)
        {
            return;
        }

        var candidate = Draft();
        try
        {
            ValidateDraft(candidate);
        }
        catch (ConfigurationException ex)
        {
            _ctx.Dialogs.Error("Connection test", ex.Message);
            return;
        }

        TestHeadline = "Testing …";
        TestLevel = null;
        var watch = Stopwatch.StartNew();
        var token = ReplacingToken && !string.IsNullOrWhiteSpace(NewToken) ? NewToken.Trim() : null;
        var unchanged = !IsDirty || token is null && candidate.Url == _original.Url;
        var result = await _ctx.Tester.TestAsync(candidate, token, persist: unchanged);
        watch.Stop();

        TestLines.Clear();
        Features.Clear();
        if (!result.Ok)
        {
            TestHeadline = result.Error ?? "Connection failed";
            TestLevel = StatusLevel.Error;
            Items[Items.IndexOf(Items.First(x => x.Id == _original.Id))] = ToItem(_ctx.SafeInstances().FirstOrDefault(i => i.Id == _original.Id) ?? _original);
            return;
        }

        _ctx.Projects.Remember(candidate.Id, result.Projects);
        TestHeadline = $"Server reachable · {watch.Elapsed.TotalSeconds.ToString("0.0", Culture)} s";
        TestLevel = StatusLevel.Ok;
        candidate.LastAuthFailure = null;
        FillDetails(candidate, result.Capabilities, result.Projects.Count(p => !candidate.IsHidden(p.Key)));
        if (unchanged)
        {
            _original = _ctx.SafeInstances().FirstOrDefault(i => i.Id == candidate.Id) ?? _original;
            var index = Items.IndexOf(Items.First(x => x.Id == candidate.Id));
            Items[index] = ToItem(_original);
            _selected = Items[index];
            OnPropertyChanged(nameof(Selected));
            _ctx.NotifyConfigurationChanged();
        }
    }

    private Instance Draft()
    {
        var i = _original!.Clone();
        i.Name = Name.Trim();
        i.Url = Url.Trim();
        i.AllowHttp = AllowHttp;
        i.IsDefault = IsDefault;
        i.ReminderDays = ReminderDays;
        i.TokenExpiresAt = Expires is { } d ? new DateTimeOffset(d.Date.AddHours(12)) : null;
        return i;
    }

    internal static void ValidateDraft(Instance i)
    {
        if (string.IsNullOrWhiteSpace(i.Name) || i.Name.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
        {
            throw new ConfigurationException("Short name: letters, digits, “-” and “_” only, e.g. SONAR.");
        }

        if (!Uri.TryCreate(i.Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
        {
            throw new ConfigurationException($"“{i.Url}” is not a valid URL – e.g. https://sonar.example.local");
        }

        if (uri.Scheme == "http" && !i.AllowHttp)
        {
            throw new ConfigurationException("Plain HTTP sends the token unencrypted – tick “Allow plain HTTP” for test servers only.");
        }
    }

    public bool Save()
    {
        if (_original is null)
        {
            return true;
        }

        var draft = Draft();
        if (draft.Url != _original.Url)
        {
            // Another server: what was detected for the old one no longer applies.
            draft.Detected = null;
            draft.LastAuthFailure = null;
            _ctx.Projects.Forget(draft.Id);
        }

        var token = ReplacingToken && !string.IsNullOrWhiteSpace(NewToken) ? NewToken.Trim() : null;
        if (token is not null)
        {
            draft.LastAuthFailure = null;
        }

        try
        {
            ValidateDraft(draft);
            _ctx.Instances.Save(draft, token);
        }
        catch (Exception ex) when (ex is ConfigurationException or IOException or UnauthorizedAccessException or PlatformNotSupportedException or TimeoutException)
        {
            _ctx.Dialogs.Error("Not saved", SecretScrubber.Scrub(ex.Message, token));
            return false;
        }

        IsDirty = false;
        _ctx.NotifyConfigurationChanged();
        Reload(draft.Id);
        return true;
    }

    private void Remove()
    {
        if (_original is not { } i)
        {
            return;
        }

        if (!_ctx.Dialogs.Confirm("Remove instance", $"Remove {i.Name} and its stored token?\nThe AI can no longer use this instance. Permissions set for it are kept."))
        {
            return;
        }

        try
        {
            _ctx.Instances.Remove(i.Name);
        }
        catch (Exception ex) when (ex is ConfigurationException or IOException or UnauthorizedAccessException or TimeoutException)
        {
            _ctx.Dialogs.Error("Not removed", ex.Message);
            return;
        }

        _ctx.Projects.Forget(i.Id);
        IsDirty = false;
        _original = null;
        _ctx.NotifyConfigurationChanged();
        Reload();
    }

    public bool ConfirmLeave()
    {
        if (!IsDirty)
        {
            return true;
        }

        return _ctx.Dialogs.AskSaveChanges($"Save changes to {_original?.Name}?") switch
        {
            true => Save(),
            false => Discard(),
            null => false,
        };
    }

    private bool Discard()
    {
        IsDirty = false;
        return true;
    }

    private void Edit<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (Set(ref field, value, name) && !_loading)
        {
            IsDirty = true;
        }
    }
}
