using System.Collections.ObjectModel;
using System.Windows.Input;
using SonarMcp.Core.Instances;
using SonarMcp.Manager.Core.Clients;
using SonarMcp.Manager.Core.Mvvm;

namespace SonarMcp.Manager.Core.ViewModels;

public sealed record ClientAction(string Text, ICommand Command, bool IsPrimary = false);

/// <summary>
/// One client card on "MCP clients": the setup prompt to paste into an AI assistant (as in the AzDO MCP
/// Manager), the config snippet and the one-click actions.
/// </summary>
public sealed class ClientCard(ClientKind kind, string name, string snippet, string? description, string prompt = "", string promptTarget = "") : ObservableObject
{
    private Pill _status = new("not set up", null);
    private string? _warning;

    public ClientKind Kind { get; } = kind;

    public string Name { get; } = name;

    /// <summary>Command or JSON for the client's config.</summary>
    public string Snippet { get; } = snippet;

    /// <summary>Prompt that makes the assistant set up the server itself; no token, no server URL.</summary>
    public string Prompt { get; } = prompt;

    /// <summary>"Paste into Claude Code", …</summary>
    public string PromptTarget { get; } = promptTarget;

    public string? Description { get; } = description;

    public Pill Status { get => _status; set => Set(ref _status, value); }

    public string? Warning { get => _warning; set => Set(ref _warning, value); }

    public ObservableCollection<ClientAction> Actions { get; } = [];
}

/// <summary>Page "MCP clients".</summary>
public sealed class ClientsViewModel : ObservableObject
{
    public const string Intro = "Copy a setup prompt and paste it into the AI client – it changes its own configuration. Each client starts its own sonar-mcp.exe --stdio; configs hold only the program path, never a token.";

    private readonly ManagerContext _ctx;

    public ClientsViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        var setup = ctx.Clients;
        RelayCommand Copy(Func<string> text) => new(() => _ctx.Dialogs.CopyText(text()));

        ClientCard Card(ClientKind kind, string name, string? description) =>
            new(kind, name, setup.Snippet(kind), description, setup.Prompt(kind), ClientSetupService.PromptTarget(kind));

        var claudeCode = Card(ClientKind.ClaudeCode, "Claude Code", null);
        claudeCode.Actions.Add(new("Copy prompt", Copy(() => setup.Prompt(ClientKind.ClaudeCode)), true));
        claudeCode.Actions.Add(new("Copy command", Copy(() => setup.ClaudeCodeCommand)));
        claudeCode.Actions.Add(new("Run", new AsyncCommand(() => RunAsync(setup.AddToClaudeCodeAsync), onError: Fail)));
        claudeCode.Actions.Add(new("Remove", new AsyncCommand(() => RunAsync(setup.RemoveFromClaudeCodeAsync), onError: Fail)));

        var openCode = Card(ClientKind.OpenCodeWsl, "OpenCode (WSL)", null);
        openCode.Actions.Add(new("Copy prompt", Copy(() => setup.Prompt(ClientKind.OpenCodeWsl)), true));
        openCode.Actions.Add(new("Copy JSON", Copy(() => setup.Snippet(ClientKind.OpenCodeWsl))));

        var desktop = Card(ClientKind.ClaudeDesktop, "Claude Desktop", "Or “Write to config”: adds the server to claude_desktop_config.json of this user. A backup is kept.");
        desktop.Actions.Add(new("Copy prompt", Copy(() => setup.Prompt(ClientKind.ClaudeDesktop)), true));
        desktop.Actions.Add(new("Write to config", new RelayCommand(() => Write(setup.WriteClaudeDesktop))));
        desktop.Actions.Add(new("Copy JSON", Copy(() => setup.Snippet(ClientKind.ClaudeDesktop))));
        desktop.Actions.Add(new("Remove", new RelayCommand(() => Remove(ClientKind.ClaudeDesktop))));

        var vscode = Card(ClientKind.VsCode, "VS Code / Copilot", "Or “Write to config”: adds the server to the user mcp.json of VS Code. A backup is kept.");
        vscode.Actions.Add(new("Copy prompt", Copy(() => setup.Prompt(ClientKind.VsCode)), true));
        vscode.Actions.Add(new("Write to config", new RelayCommand(() => Write(setup.WriteVsCode))));
        vscode.Actions.Add(new("Copy JSON", Copy(() => setup.Snippet(ClientKind.VsCode))));
        vscode.Actions.Add(new("Remove", new RelayCommand(() => Remove(ClientKind.VsCode))));

        Cards = [claudeCode, openCode, desktop, vscode];
        CopyPathCommand = Copy(() => setup.ExePath);
        Refresh();
    }

    public IReadOnlyList<ClientCard> Cards { get; }

    public ObservableCollection<string> TryIt { get; } = [];

    public string IntroText => Intro;

    public string ExeDisplayPath => _ctx.Environment.ServerExeDisplayPath;

    public string PathNote => _ctx.Environment.IsInstalled
        ? "The path stays the same after updates."
        : "Portable: the path changes when the folder is moved – then set the clients up again.";

    public RelayCommand CopyPathCommand { get; }

    public void Refresh()
    {
        var now = _ctx.Time.GetUtcNow();
        var recent = LogViewModel.Collapse(_ctx.Audit.Read(now.AddDays(-30), now.AddMinutes(1)));
        var servers = _ctx.Host.Servers;
        foreach (var state in _ctx.Clients.DetectAll())
        {
            var card = Cards.First(c => c.Kind == state.Kind);
            var row = OverviewViewModel.ClientRowFor(state, servers, recent, now);
            card.Status = row.Status.Text == "active" ? new Pill("active · " + row.Detail.Split(" · ")[0], StatusLevel.Ok) : row.Status;
            card.Warning = state.Problem;
        }

        var instance = _ctx.SafeInstances().FirstOrDefault(i => i.IsDefault) ?? (_ctx.SafeInstances() is { Count: > 0 } all ? all[0] : null);
        var project = instance is null ? null : _ctx.Projects.Known(instance.Id) is { Count: > 0 } known ? known[0].Key : null;
        TryIt.Clear();
        foreach (var q in ClientSetupService.TryIt(instance?.Name, project))
        {
            TryIt.Add(q);
        }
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

    private void Remove(ClientKind kind)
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

    private async Task RunAsync(Func<CancellationToken, Task<(bool Ok, string Output)>> run)
    {
        var (ok, output) = await run(CancellationToken.None);
        if (ok)
        {
            _ctx.Dialogs.Info("Claude Code", string.IsNullOrWhiteSpace(output) ? "Done." : output);
        }
        else
        {
            _ctx.Dialogs.Error("Claude Code", output);
        }

        Refresh();
    }

    private void Fail(Exception ex) => _ctx.Dialogs.Error("Error", ex.Message);
}
