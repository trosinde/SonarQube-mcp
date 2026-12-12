using System.Collections.ObjectModel;
using System.Windows.Input;
using SonarMcp.Core.Instances;
using SonarMcp.Manager.Core.Clients;
using SonarMcp.Manager.Core.Mvvm;

namespace SonarMcp.Manager.Core.ViewModels;

public sealed record ClientAction(string Text, ICommand Command, bool IsPrimary = false);

/// <summary>One side of a tool card: the command-line or the desktop variant of a tool.</summary>
public sealed class ClientCard : ObservableObject
{
    private Pill _status = new("not set up", null);
    private string? _warning;
    private bool _isPromptOpen;
    private bool _isWsl;
    private string _testQuestion = "";

    public ClientCard(ClientKind? kind, string name, bool isDesktop)
    {
        Kind = kind;
        Name = name;
        IsDesktop = isDesktop;
        TogglePromptCommand = new RelayCommand(() => IsPromptOpen = !IsPromptOpen);
    }

    /// <summary>The client this side configures; null for OpenCode Desktop, which has no configuration of its own.</summary>
    public ClientKind? Kind { get; }

    public string Name { get; }

    public bool IsDesktop { get; }

    public string Badge => IsDesktop ? "Desktop" : "CLI";

    public Pill Status { get => _status; set => Set(ref _status, value); }

    /// <summary>Hint when the side needs attention (file faulty, entry twice, CLI missing).</summary>
    public string? Warning { get => _warning; set => Set(ref _warning, value); }

    /// <summary>True for OpenCode Desktop: no entry, no prompt, only status and explanation.</summary>
    public bool IsInfoOnly => Kind is null;

    public bool HasPrompt => !IsInfoOnly;

    /// <summary>OpenCode only: the switch "Windows | WSL".</summary>
    public bool HasPlatformSwitch { get; init; }

    /// <summary>OpenCode only: show the WSL variant (entry with /mnt/… path, WSL prompt).</summary>
    public bool IsWsl
    {
        get => _isWsl;
        set
        {
            if (Set(ref _isWsl, value))
            {
                OnPropertyChanged(nameof(IsWindows));
                OnPropertyChanged(nameof(Location));
                OnPropertyChanged(nameof(Snippet));
                OnPropertyChanged(nameof(Prompt));
                OnPropertyChanged(nameof(Actions));
                OnPropertyChanged(nameof(Status));
                PlatformChanged?.Invoke();
            }
        }
    }

    public bool IsWindows => !_isWsl;

    public RelayCommand? ShowWindowsCommand { get; init; }

    public RelayCommand? ShowWslCommand { get; init; }

    /// <summary>Raised when "Windows | WSL" changes, so the page can refresh the status.</summary>
    public Action? PlatformChanged { get; set; }

    public string WindowsLocation { get; init; } = "";

    public string WslLocation { get; init; } = "";

    public string Location => _isWsl ? WslLocation : WindowsLocation;

    public string? WindowsSnippet { get; init; }

    public string? WslSnippet { get; init; }

    /// <summary>Command or JSON entry; null when the side has none.</summary>
    public string? Snippet => _isWsl ? WslSnippet : WindowsSnippet;

    public string WindowsPrompt { get; init; } = "";

    public string WslPrompt { get; init; } = "";

    public string Prompt => _isWsl ? WslPrompt : WindowsPrompt;

    public string PromptTarget { get; init; } = "";

    public string TestQuestion { get => _testQuestion; set => Set(ref _testQuestion, value); }

    public RelayCommand? CopyPromptCommand { get; init; }

    public bool IsPromptOpen
    {
        get => _isPromptOpen;
        set
        {
            if (Set(ref _isPromptOpen, value))
            {
                OnPropertyChanged(nameof(PromptToggleText));
            }
        }
    }

    public string PromptToggleText => _isPromptOpen ? "Hide prompt" : "Show prompt";

    public RelayCommand TogglePromptCommand { get; }

    public ObservableCollection<ClientAction> WindowsActions { get; } = [];

    public ObservableCollection<ClientAction> WslActions { get; } = [];

    public ObservableCollection<ClientAction> Actions => _isWsl ? WslActions : WindowsActions;
}

/// <summary>One tool (Claude, GitHub Copilot, OpenCode) with a toggle between its CLI and desktop side.</summary>
public sealed class ToolCard : ObservableObject
{
    private bool _isDesktop;

    public ToolCard(string name, ClientCard cli, ClientCard desktop)
    {
        Name = name;
        Cli = cli;
        Desktop = desktop;
        ShowCliCommand = new RelayCommand(() => IsDesktop = false);
        ShowDesktopCommand = new RelayCommand(() => IsDesktop = true);
    }

    public string Name { get; }

    public ClientCard Cli { get; }

    public ClientCard Desktop { get; }

    /// <summary>False: the command-line side is shown (default).</summary>
    public bool IsDesktop
    {
        get => _isDesktop;
        set
        {
            if (Set(ref _isDesktop, value))
            {
                OnPropertyChanged(nameof(IsCli));
                OnPropertyChanged(nameof(Active));
            }
        }
    }

    public bool IsCli => !_isDesktop;

    public ClientCard Active => _isDesktop ? Desktop : Cli;

    public RelayCommand ShowCliCommand { get; }

    public RelayCommand ShowDesktopCommand { get; }
}

/// <summary>Page "Connect MCP clients".</summary>
public sealed class ClientsViewModel : ObservableObject
{
    public const string Intro = "Pick CLI or Desktop per tool and copy the setup prompt into it – the tool adds the server to its own configuration. Tokens stay in your user profile, never in a client configuration.";
    public const string PathNote = "The path stays the same after updates. Every change makes a backup of the client file first.";
    public const string PortablePathNote = "Portable: the path changes when the folder is moved – then add the server again. Every change makes a backup of the client file first.";
    public const string OpenCodeDesktopText = "No config of its own: uses the configuration of the OpenCode server it connects to (Windows or WSL).";

    private readonly ManagerContext _ctx;

    public ClientsViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        var setup = ctx.Clients;
        RelayCommand Copy(Func<string> text) => new(() => _ctx.Dialogs.CopyText(text()));
        ClientAction Remove(ClientKind kind) => new("Remove", new RelayCommand(() => RemoveEntry(kind)));

        ClientCard Side(ClientKind kind, string name, bool desktop, string location) => new(kind, name, desktop)
        {
            WindowsLocation = location,
            WindowsSnippet = setup.Snippet(kind),
            WindowsPrompt = setup.Prompt(kind),
            PromptTarget = ClientSetupService.PromptTarget(kind),
            CopyPromptCommand = Copy(() => setup.Prompt(kind)),
        };

        var claudeCode = Side(ClientKind.ClaudeCode, "Claude Code", false, "User scope · registered with the claude command line");
        claudeCode.WindowsActions.Add(new("Run", new AsyncCommand(() => RunAsync(setup.AddToClaudeCodeAsync, "Added."), onError: Fail), true));
        claudeCode.WindowsActions.Add(new("Copy command", Copy(() => setup.ClaudeCodeCommand)));
        claudeCode.WindowsActions.Add(new("Remove", new AsyncCommand(() => RunAsync(setup.RemoveFromClaudeCodeAsync, "Removed."), onError: Fail)));

        var claudeDesktop = Side(ClientKind.ClaudeDesktop, "Claude Desktop", true, $"{setup.ClaudeDesktopConfig} · “mcpServers”");
        claudeDesktop.WindowsActions.Add(new("Write to config", new RelayCommand(() => Write(setup.WriteClaudeDesktop)), true));
        claudeDesktop.WindowsActions.Add(Remove(ClientKind.ClaudeDesktop));

        var copilotCli = Side(ClientKind.CopilotCli, "Copilot CLI", false, $"{setup.CopilotCliConfig} · “mcpServers”");
        copilotCli.WindowsActions.Add(new("Write to config", new RelayCommand(() => Write(setup.WriteCopilotCli)), true));
        copilotCli.WindowsActions.Add(new("Copy command", Copy(() => setup.CopilotCliCommand)));
        copilotCli.WindowsActions.Add(Remove(ClientKind.CopilotCli));

        var vscode = Side(ClientKind.VsCode, "VS Code", true, $"{setup.VsCodeUserConfig} · “servers”");
        vscode.WindowsActions.Add(new("User mcp.json", new RelayCommand(() => Write(() => setup.WriteVsCode())), true));
        vscode.WindowsActions.Add(new("Workspace .vscode/mcp.json …", new RelayCommand(WriteWorkspace)));
        vscode.WindowsActions.Add(Remove(ClientKind.VsCode));

        ClientCard? openCodeRef = null;
        var openCode = new ClientCard(ClientKind.OpenCode, "OpenCode", false)
        {
            HasPlatformSwitch = true,
            WindowsLocation = setup.OpenCodeConfig,
            WslLocation = ClientSetupService.OpenCodeWslConfig + " (in WSL) · the Manager cannot write into WSL",
            WindowsSnippet = setup.Snippet(ClientKind.OpenCode),
            WslSnippet = setup.Snippet(ClientKind.OpenCodeWsl),
            WindowsPrompt = setup.Prompt(ClientKind.OpenCode),
            WslPrompt = setup.Prompt(ClientKind.OpenCodeWsl),
            PromptTarget = ClientSetupService.PromptTarget(ClientKind.OpenCode),
            CopyPromptCommand = Copy(() => openCodeRef!.Prompt),
            ShowWindowsCommand = new RelayCommand(() => openCodeRef!.IsWsl = false),
            ShowWslCommand = new RelayCommand(() => openCodeRef!.IsWsl = true),
        };
        openCodeRef = openCode;
        openCode.PlatformChanged = Refresh;
        openCode.WindowsActions.Add(new("Write to config", new RelayCommand(() => Write(setup.WriteOpenCode)), true));
        openCode.WindowsActions.Add(new("Copy JSON", Copy(() => setup.Snippet(ClientKind.OpenCode))));
        openCode.WindowsActions.Add(Remove(ClientKind.OpenCode));
        openCode.WslActions.Add(new("Copy JSON", Copy(() => setup.Snippet(ClientKind.OpenCodeWsl)), true));

        var openCodeDesktop = new ClientCard(null, "OpenCode Desktop", true) { WindowsLocation = OpenCodeDesktopText };
        openCodeDesktop.WindowsActions.Add(new("Copy config path", Copy(() => setup.OpenCodeConfig)));

        Tools =
        [
            new ToolCard("Claude", claudeCode, claudeDesktop),
            new ToolCard("GitHub Copilot", copilotCli, vscode),
            new ToolCard("OpenCode", openCode, openCodeDesktop),
        ];
        Cards = [claudeCode, claudeDesktop, copilotCli, vscode, openCode];
        CopyPathCommand = Copy(() => setup.ExePath);
        Refresh();
    }

    /// <summary>The three tool cards shown on the page.</summary>
    public IReadOnlyList<ToolCard> Tools { get; }

    /// <summary>All sides that configure a client (without OpenCode Desktop), in page order.</summary>
    public IReadOnlyList<ClientCard> Cards { get; }

    public string IntroText => Intro;

    public string PathNoteText => _ctx.Environment.IsInstalled ? PathNote : PortablePathNote;

    public string ExeDisplayPath => _ctx.Environment.ServerExeDisplayPath;

    public string ServerCommand => "sonar-mcp.exe --stdio";

    public RelayCommand CopyPathCommand { get; }

    public void Refresh()
    {
        // The projects become known after the first listing, so the question is set on every refresh.
        var question = ClientSetupService.TestQuestion(TestProject());
        foreach (var state in _ctx.Clients.DetectAll())
        {
            var card = Cards.First(c => c.Kind == state.Kind);
            card.Status = StatusOf(card, state);
            card.Warning = state.Problem ?? state.Warning;
            card.TestQuestion = question;
            if (state.Kind == ClientKind.CopilotCli && card.Warning is null && ClientSetupService.FindCopilotCli() is null)
            {
                card.Warning = ClientSetupService.CopilotCliMissing;
            }
        }

        var openCode = Tools[2].Cli;
        Tools[2].Desktop.Status = new Pill("uses OpenCode config", openCode.Status.Level is StatusLevel.Ok or StatusLevel.Warning ? openCode.Status.Level : null);
    }

    /// <summary>First project of the default instance that is known and visible to the AI.</summary>
    private string? TestProject()
    {
        var instances = _ctx.SafeInstances();
        var instance = instances.FirstOrDefault(i => i.IsDefault) ?? (instances.Count > 0 ? instances[0] : null);
        return instance is null ? null : _ctx.Projects.Known(instance.Id)?.FirstOrDefault(p => !instance.IsHidden(p.Key))?.Key;
    }

    private static Pill StatusOf(ClientCard card, ClientState state)
    {
        if (card.IsWsl)
        {
            return new Pill("copy to set up", null);
        }

        if (state.Problem is not null)
        {
            return new Pill("File faulty", StatusLevel.Error);
        }

        if (state.Warning is not null)
        {
            return new Pill("check", StatusLevel.Warning);
        }

        if (!state.IsConfigured)
        {
            return new Pill("not set up", null);
        }

        return state.Detail is null ? new Pill("set up", StatusLevel.Ok) : new Pill("set up · " + state.Detail, StatusLevel.Ok);
    }

    private void Write(Func<WriteResult> write)
    {
        try
        {
            var result = write();
            _ctx.Dialogs.Info("Added", result.BackupPath is null
                ? $"Added to\n{result.Path}\n\nRestart the client so it loads the server."
                : $"Added to\n{result.Path}\n\nBackup: {Path.GetFileName(result.BackupPath)}\nRestart the client so it loads the server.");
        }
        catch (ClientConfigException ex)
        {
            _ctx.Dialogs.Error("Not added", $"The file was not changed.\n{ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ctx.Dialogs.Error("Not added", ex.Message);
        }

        Refresh();
    }

    private void WriteWorkspace()
    {
        var folder = _ctx.Dialogs.PickFolder("Choose workspace folder");
        if (folder is not null)
        {
            Write(() => _ctx.Clients.WriteVsCode(folder));
        }
    }

    private void RemoveEntry(ClientKind kind)
    {
        if (!_ctx.Dialogs.Confirm("Remove", $"Remove “{ClientSetupService.ServerName}” from {ClientSetupService.DisplayName(kind)}? A backup of the file is kept."))
        {
            return;
        }

        try
        {
            var result = _ctx.Clients.RemoveEntry(kind);
            _ctx.Dialogs.Info("Remove", result is null ? "The server was not set up there." : $"Removed from\n{result.Path}\n\nBackup: {Path.GetFileName(result.BackupPath)}");
        }
        catch (ClientConfigException ex)
        {
            _ctx.Dialogs.Error("Not removed", $"The file was not changed.\n{ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ctx.Dialogs.Error("Not removed", ex.Message);
        }

        Refresh();
    }

    private async Task RunAsync(Func<CancellationToken, Task<(bool Ok, string Output)>> run, string done)
    {
        var (ok, output) = await run(CancellationToken.None);
        if (ok)
        {
            _ctx.Dialogs.Info("Claude Code", string.IsNullOrWhiteSpace(output) ? done : output);
        }
        else
        {
            _ctx.Dialogs.Error("Claude Code", output);
        }

        Refresh();
    }

    private void Fail(Exception ex) => _ctx.Dialogs.Error("Error", ex.Message);
}
