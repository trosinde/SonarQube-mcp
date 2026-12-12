using System.Text.Json.Nodes;
using SonarMcp.Core.Audit;
using SonarMcp.Manager.Core.Clients;
using SonarMcp.Manager.Core.Services;
using SonarMcp.Manager.Core.ViewModels;

namespace SonarMcp.Tests;

/// <summary>Change unify-client-setup: Copilot CLI, OpenCode 1.x/2.x and WSL, Remove, tool cards with CLI | Desktop toggle.</summary>
public class ClientSetupFamilyTests
{
    private static ClientSetupService Setup(TempDir dir) => new(new ManagerEnvironment
    {
        LocalAppData = Path.Join(dir.Path, "Local"),
        AppData = Path.Join(dir.Path, "Roaming"),
        UserProfile = dir.Path,
        AppDirectory = Path.Join(dir.Path, "Local", "SonarMcp", "current"),
    });

    [Fact]
    public void Copilot_cli_entry_is_written_and_detected()
    {
        using var dir = new TempDir();
        var s = Setup(dir);
        Assert.Equal(Path.Join(dir.Path, ".copilot", "mcp-config.json"), s.CopilotCliConfig);
        Assert.False(s.Detect(ClientKind.CopilotCli).IsConfigured);

        Directory.CreateDirectory(Path.GetDirectoryName(s.CopilotCliConfig)!);
        File.WriteAllText(s.CopilotCliConfig, """{ "mcpServers": { "other": { "type": "local", "command": "other.exe" } } }""");
        var r = s.WriteCopilotCli();

        var json = JsonNode.Parse(File.ReadAllText(s.CopilotCliConfig))!;
        var entry = json["mcpServers"]!["sonarqube"]!;
        Assert.Equal("local", entry["type"]!.GetValue<string>());
        Assert.Equal(s.ExePath, entry["command"]!.GetValue<string>());
        Assert.Equal("--stdio", entry["args"]![0]!.GetValue<string>());
        Assert.Equal("*", entry["tools"]![0]!.GetValue<string>());
        Assert.Equal("other.exe", json["mcpServers"]!["other"]!["command"]!.GetValue<string>());
        Assert.NotNull(r.BackupPath);
        Assert.True(s.Detect(ClientKind.CopilotCli).IsConfigured);
        Assert.DoesNotContain("http", File.ReadAllText(s.CopilotCliConfig), StringComparison.Ordinal);
    }

    [Fact]
    public void Copilot_cli_command_and_cli_detection()
    {
        using var dir = new TempDir();
        var s = Setup(dir);
        Assert.Equal($"copilot mcp add sonarqube -- \"{s.ExePath}\" --stdio", s.CopilotCliCommand);
        Assert.Null(ClientSetupService.FindCopilotCli(dir.Path));
        File.WriteAllText(Path.Join(dir.Path, "copilot.cmd"), "");
        Assert.Equal(Path.Join(dir.Path, "copilot.cmd"), ClientSetupService.FindCopilotCli(dir.Path));
    }

    [Fact]
    public void Opencode_new_file_gets_format_1x()
    {
        using var dir = new TempDir();
        var s = Setup(dir);
        Assert.Equal(OpenCodeFormat.V1, s.DetectOpenCodeFormat());
        s.WriteOpenCode();
        var json = JsoncEditor.Parse(File.ReadAllText(s.OpenCodeConfig))!;
        Assert.NotNull(json["mcp"]!["sonarqube"]);
        Assert.Null(json["mcp"]!["servers"]);
        var state = s.Detect(ClientKind.OpenCode);
        Assert.True(state.IsConfigured);
        Assert.Equal("format 1.x", state.Detail);
    }

    [Fact]
    public void Opencode_2x_file_gets_entry_under_servers_and_keeps_others()
    {
        using var dir = new TempDir();
        var s = Setup(dir);
        Directory.CreateDirectory(Path.GetDirectoryName(s.OpenCodeConfig)!);
        File.WriteAllText(s.OpenCodeConfig, """
            {
              // comment stays
              "mcp": {
                "servers": {
                  "other": { "type": "local", "command": ["other"] }
                }
              }
            }
            """);
        Assert.Equal(OpenCodeFormat.V2, s.DetectOpenCodeFormat());

        s.WriteOpenCode();
        var text = File.ReadAllText(s.OpenCodeConfig);
        Assert.Contains("// comment stays", text, StringComparison.Ordinal);
        var json = JsoncEditor.Parse(text)!;
        Assert.Equal(s.ExePath, json["mcp"]!["servers"]!["sonarqube"]!["command"]![0]!.GetValue<string>());
        Assert.NotNull(json["mcp"]!["servers"]!["other"]);
        Assert.Null(json["mcp"]!["sonarqube"]);
        var state = s.Detect(ClientKind.OpenCode);
        Assert.True(state.IsConfigured);
        Assert.Null(state.Warning);
        Assert.Equal("format 2.x", state.Detail);
    }

    [Fact]
    public void Wsl_path_conversion()
    {
        Assert.Equal("/mnt/c/Users/max.muster/AppData/Local/SonarMcp/current/sonar-mcp.exe",
            ClientSetupService.ToWslPath(@"C:\Users\max.muster\AppData\Local\SonarMcp\current\sonar-mcp.exe"));
        Assert.Equal("/mnt/d/tools/sonar-mcp.exe", ClientSetupService.ToWslPath(@"D:\tools\sonar-mcp.exe"));
        Assert.Equal("relative/sonar-mcp.exe", ClientSetupService.ToWslPath(@"relative\sonar-mcp.exe"));
    }

    [Fact]
    public void Wsl_entry_uses_mnt_path()
    {
        using var dir = new TempDir();
        var s = Setup(dir);
        var entry = s.OpenCodeWslEntry();
        Assert.Equal(s.WslExePath, entry["command"]![0]!.GetValue<string>());
        Assert.Equal("--stdio", entry["command"]![1]!.GetValue<string>());
        Assert.True(entry["enabled"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Page_has_three_tools_with_cli_first()
    {
        await using var m = new ManagerHarness();
        var vm = new ClientsViewModel(m.Ctx);
        Assert.Equal(
            [("Claude Code", "Claude Desktop"), ("Copilot CLI", "VS Code"), ("OpenCode", "OpenCode Desktop")],
            vm.Tools.Select(t => (t.Cli.Name, t.Desktop.Name)));
        Assert.All(vm.Tools, t => Assert.Same(t.Cli, t.Active));
        Assert.All(vm.Tools, t => Assert.Equal(("CLI", "Desktop"), (t.Cli.Badge, t.Desktop.Badge)));

        var claude = vm.Tools[0];
        claude.ShowDesktopCommand.Execute(null);
        Assert.True(claude.IsDesktop);
        Assert.Same(claude.Desktop, claude.Active);
        claude.ShowCliCommand.Execute(null);
        Assert.Same(claude.Cli, claude.Active);
    }

    [Fact]
    public async Task Page_prompt_is_folded_and_copy_works_folded()
    {
        await using var m = new ManagerHarness();
        var vm = new ClientsViewModel(m.Ctx);
        var copilot = vm.Tools[1].Cli;
        Assert.False(copilot.IsPromptOpen);
        Assert.Equal("Show prompt", copilot.PromptToggleText);

        copilot.CopyPromptCommand!.Execute(null);
        Assert.Equal(m.Ctx.Clients.Prompt(ClientKind.CopilotCli), m.Dialogs.Clipboard);

        copilot.TogglePromptCommand.Execute(null);
        Assert.True(copilot.IsPromptOpen);
        Assert.Equal("Hide prompt", copilot.PromptToggleText);
    }

    [Fact]
    public async Task Page_opencode_wsl_switch()
    {
        await using var m = new ManagerHarness();
        var vm = new ClientsViewModel(m.Ctx);
        var openCode = vm.Tools[2].Cli;
        Assert.True(openCode.HasPlatformSwitch);
        Assert.True(openCode.IsWindows);
        Assert.Contains(m.Ctx.Clients.ExePath.Replace("\\", "\\\\", StringComparison.Ordinal), openCode.Snippet, StringComparison.Ordinal);

        openCode.ShowWslCommand!.Execute(null);
        Assert.True(openCode.IsWsl);
        Assert.Contains(m.Ctx.Clients.WslExePath, openCode.Snippet, StringComparison.Ordinal);
        Assert.Equal(m.Ctx.Clients.Prompt(ClientKind.OpenCodeWsl), openCode.Prompt);
        Assert.Equal(["Copy JSON"], openCode.Actions.Select(a => a.Text));
        Assert.Equal("copy to set up", openCode.Status.Text);

        openCode.CopyPromptCommand!.Execute(null);
        Assert.Equal(m.Ctx.Clients.Prompt(ClientKind.OpenCodeWsl), m.Dialogs.Clipboard);

        openCode.ShowWindowsCommand!.Execute(null);
        Assert.Equal("not set up", openCode.Status.Text);
    }

    [Fact]
    public async Task Page_opencode_desktop_has_no_prompt_and_mirrors_status()
    {
        await using var m = new ManagerHarness();
        var vm = new ClientsViewModel(m.Ctx);
        var desktop = vm.Tools[2].Desktop;
        Assert.True(desktop.IsInfoOnly);
        Assert.False(desktop.HasPrompt);
        Assert.Null(desktop.Snippet);
        Assert.Equal(ClientsViewModel.OpenCodeDesktopText, desktop.Location);
        Assert.DoesNotContain(desktop, vm.Cards);
        Assert.Equal(("uses OpenCode config", "n"), (desktop.Status.Text, desktop.Status.Tone));

        m.Ctx.Clients.WriteOpenCode();
        vm.Refresh();
        Assert.Equal(("uses OpenCode config", "g"), (desktop.Status.Text, desktop.Status.Tone));
    }

    [Fact]
    public async Task Page_copilot_hint_and_write_without_the_cli()
    {
        await using var m = new ManagerHarness();
        var side = new ClientsViewModel(m.Ctx).Tools[1].Cli;
        side.Actions.Single(a => a.Text == "Write to config").Command.Execute(null);
        Assert.Equal("set up", side.Status.Text);
        Assert.Equal(ClientSetupService.FindCopilotCli() is null ? ClientSetupService.CopilotCliMissing : null, side.Warning);
    }

    [Fact]
    public async Task Page_workspace_button_writes_the_workspace_file()
    {
        await using var m = new ManagerHarness();
        var folder = Path.Join(m.Profile, "workspace");
        m.Dialogs.Folder = folder;
        var side = new ClientsViewModel(m.Ctx).Tools[1].Desktop;
        side.Actions.Single(a => a.Text == "Workspace .vscode/mcp.json …").Command.Execute(null);
        var json = JsonNode.Parse(File.ReadAllText(Path.Join(folder, ".vscode", "mcp.json")))!;
        Assert.Equal(m.Ctx.Clients.ExePath, json["servers"]!["sonarqube"]!["command"]!.GetValue<string>());
        Assert.False(File.Exists(m.Ctx.Clients.VsCodeUserConfig));
    }

    [Fact]
    public async Task Page_faulty_file_is_reported()
    {
        await using var m = new ManagerHarness();
        var path = m.Ctx.Clients.CopilotCliConfig;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ \"mcpServers\": ");
        var side = new ClientsViewModel(m.Ctx).Tools[1].Cli;
        Assert.Equal(("File faulty", "r"), (side.Status.Text, side.Status.Tone));
        side.Actions.Single(a => a.Text == "Write to config").Command.Execute(null);
        Assert.Equal("{ \"mcpServers\": ", File.ReadAllText(path));
        Assert.StartsWith("error: The file was not changed.", m.Dialogs.Messages[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Remove_copilot_cli_keeps_other_servers()
    {
        using var dir = new TempDir();
        var s = Setup(dir);
        Assert.Null(s.RemoveEntry(ClientKind.CopilotCli));
        s.WriteEntry(s.CopilotCliConfig, ["mcpServers", "other"], new JsonObject { ["command"] = "other.exe" });
        s.WriteCopilotCli();

        Assert.NotNull(s.RemoveEntry(ClientKind.CopilotCli)!.BackupPath);
        var servers = JsonNode.Parse(File.ReadAllText(s.CopilotCliConfig))!["mcpServers"]!;
        Assert.Null(servers["sonarqube"]);
        Assert.NotNull(servers["other"]);
        Assert.False(s.Detect(ClientKind.CopilotCli).IsConfigured);
    }

    [Fact]
    public void Remove_opencode_clears_both_levels_and_keeps_the_rest()
    {
        using var dir = new TempDir();
        var s = Setup(dir);
        Directory.CreateDirectory(Path.GetDirectoryName(s.OpenCodeConfig)!);
        File.WriteAllText(s.OpenCodeConfig, """
            {
              // comment stays
              "mcp": {
                "sonarqube": { "type": "local", "command": ["sonar-mcp.exe", "--stdio"] },
                "servers": {
                  "other": { "type": "local", "command": ["other"] },
                  "sonarqube": { "type": "local", "command": ["sonar-mcp.exe", "--stdio"] }
                }
              }
            }
            """);
        Assert.NotNull(s.Detect(ClientKind.OpenCode).Warning);

        Assert.NotNull(s.RemoveEntry(ClientKind.OpenCode));
        var text = File.ReadAllText(s.OpenCodeConfig);
        Assert.Contains("// comment stays", text, StringComparison.Ordinal);
        Assert.DoesNotContain("sonarqube", text, StringComparison.Ordinal);
        Assert.NotNull(JsoncEditor.Parse(text)!["mcp"]!["servers"]!["other"]);
        Assert.False(s.Detect(ClientKind.OpenCode).IsConfigured);
    }

    [Fact]
    public async Task Remove_is_offered_where_the_manager_writes_and_asks_first()
    {
        await using var m = new ManagerHarness();
        var vm = new ClientsViewModel(m.Ctx);
        Assert.All(vm.Cards, c => Assert.Equal("Remove", c.Actions[^1].Text));
        var openCode = vm.Tools[2].Cli;
        openCode.ShowWslCommand!.Execute(null);
        Assert.DoesNotContain(openCode.Actions, a => a.Text == "Remove");
        openCode.ShowWindowsCommand!.Execute(null);

        openCode.Actions.Single(a => a.Text == "Write to config").Command.Execute(null);
        m.Dialogs.ConfirmAnswer = false;
        openCode.Actions[^1].Command.Execute(null);
        Assert.Equal("set up · format 1.x", openCode.Status.Text);
        m.Dialogs.ConfirmAnswer = true;
        openCode.Actions[^1].Command.Execute(null);
        Assert.Equal("not set up", openCode.Status.Text);
    }

    [Fact]
    public async Task Overview_lists_all_clients()
    {
        await using var m = new ManagerHarness();
        m.Ctx.Clients.WriteCopilotCli();
        m.Log("sonar_overview", AuditOutcome.Ok, "OK", client: "OpenCode");
        var rows = new OverviewViewModel(m.Ctx).Clients;
        Assert.Equal(["Claude Code", "Claude Desktop", "GitHub Copilot CLI", "VS Code / Copilot", "OpenCode"], rows.Select(r => r.Name));
        Assert.Equal(["not set up", "not set up", "set up", "not set up", "set up"], rows.Select(r => r.Status.Text));
    }
}
