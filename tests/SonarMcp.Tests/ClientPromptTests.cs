using SonarMcp.Core.Sonar;
using SonarMcp.Manager.Core.Clients;
using SonarMcp.Manager.Core.Services;
using SonarMcp.Manager.Core.ViewModels;

namespace SonarMcp.Tests;

public class ClientPromptTests
{
    private static ClientSetupService Setup(TempDir dir) => new(new ManagerEnvironment
    {
        LocalAppData = Path.Join(dir.Path, "Local"),
        AppData = Path.Join(dir.Path, "Roaming"),
        UserProfile = dir.Path,
        AppDirectory = Path.Join(dir.Path, "Local", "SonarMcp", "current"),
    });

    private static readonly ClientKind[] All = [ClientKind.ClaudeCode, ClientKind.ClaudeDesktop, ClientKind.CopilotCli, ClientKind.VsCode, ClientKind.OpenCode];

    [Fact]
    public void Claude_code_prompt_runs_add_and_checks_list()
    {
        using var dir = new TempDir();
        var s = Setup(dir);
        var p = s.Prompt(ClientKind.ClaudeCode);
        Assert.Contains(s.ClaudeCodeCommand, p);
        Assert.Contains("claude mcp list", p);
        Assert.Equal("Paste into Claude Code", ClientSetupService.PromptTarget(ClientKind.ClaudeCode));
    }

    [Fact]
    public void Opencode_prompt_checks_version_and_keeps_both_formats()
    {
        using var dir = new TempDir();
        var s = Setup(dir);
        var p = s.Prompt(ClientKind.OpenCode);
        Assert.StartsWith("First run opencode --version.", p, StringComparison.Ordinal);
        Assert.Contains(s.OpenCodeConfig, p);
        Assert.Contains("\"sonarqube\": " + s.OpenCodeEntry().ToJsonString(), p);
        Assert.Contains("\"type\":\"local\"", p);
        Assert.Contains("with OpenCode 2.x under “mcp” → “servers”", p);
        Assert.Contains("Do not move other servers between the two levels.", p);
        Assert.DoesNotContain("move its entries up", p);
        Assert.Contains("backup copy", p);
    }

    [Fact]
    public void Opencode_wsl_prompt_uses_mnt_path()
    {
        using var dir = new TempDir();
        var s = Setup(dir);
        var p = s.Prompt(ClientKind.OpenCodeWsl);
        Assert.Contains("~/.config/opencode/opencode.json in WSL", p);
        Assert.Contains(s.WslExePath, p);
        Assert.Contains("opencode --version", p);
    }

    [Fact]
    public void Copilot_cli_prompt_runs_add_and_checks_list()
    {
        using var dir = new TempDir();
        var s = Setup(dir);
        var p = s.Prompt(ClientKind.CopilotCli);
        Assert.Contains(s.CopilotCliCommand, p);
        Assert.Contains("~/.copilot/mcp-config.json", p);
        Assert.Contains("copilot mcp list", p);
        Assert.Contains("tokens", p);
        Assert.Equal("Paste into Copilot CLI", ClientSetupService.PromptTarget(ClientKind.CopilotCli));
        Assert.Equal("Paste into Copilot Chat in agent mode", ClientSetupService.PromptTarget(ClientKind.VsCode));
    }

    [Fact]
    public void Desktop_prompt_is_for_an_assistant_with_file_access()
    {
        using var dir = new TempDir();
        var s = Setup(dir);
        Assert.Equal("for an assistant with file access (e.g. Claude Code)", ClientSetupService.PromptTarget(ClientKind.ClaudeDesktop));
        var p = s.Prompt(ClientKind.ClaudeDesktop);
        Assert.Contains("claude_desktop_config.json", p);
        Assert.Contains("“mcpServers”", p);
    }

    [Fact]
    public void Vscode_prompt_uses_user_mcp_json()
    {
        using var dir = new TempDir();
        var s = Setup(dir);
        var p = s.Prompt(ClientKind.VsCode);
        Assert.Contains(s.VsCodeUserConfig, p);
        Assert.Contains("\"type\":\"stdio\"", p);
    }

    /// <summary>Neither prompts nor snippets nor the written client files hold the token, the server URL or a project key.</summary>
    [Fact]
    public async Task Prompts_and_client_files_contain_no_token_url_or_project_key()
    {
        await using var m = new ManagerHarness();
        m.Ctx.Projects.Remember(m.H.Instance.Id, [new SonarProject("demo-project-key", "Demo Project One", null)]);
        var setup = m.Ctx.Clients;
        var vm = new ClientsViewModel(m.Ctx);
        Assert.Contains("demo-project-key", vm.Cards[0].TestQuestion);
        string[] files = [setup.WriteClaudeDesktop().Path, setup.WriteCopilotCli().Path, setup.WriteVsCode().Path, setup.WriteOpenCode().Path];
        string[] texts =
        [
            .. Enum.GetValues<ClientKind>().SelectMany(k => new[] { setup.Prompt(k), setup.Snippet(k) }),
            .. vm.Cards.SelectMany(c => new[] { c.Prompt, c.Snippet! }),
            .. files.Select(File.ReadAllText),
        ];
        foreach (var text in texts)
        {
            Assert.Contains("sonar-mcp", text);
            Assert.DoesNotContain(Fake.Token, text);
            Assert.DoesNotContain("sonar.example.local", text);
            Assert.DoesNotContain("demo-project-key", text);
            Assert.DoesNotContain("Demo Project One", text);
        }

        Assert.All(Enum.GetValues<ClientKind>(), k => Assert.Contains("tokens", setup.Prompt(k)));
    }

    [Fact]
    public async Task Test_question_with_and_without_a_visible_project()
    {
        const string general = "Test question after the restart: “Show the severity matrix for all projects.”";
        await using var m = new ManagerHarness(configure: i => i.HiddenProjects = ["OPS"]);
        var vm = new ClientsViewModel(m.Ctx);
        Assert.All(vm.Cards, c => Assert.Equal(general, c.TestQuestion));

        m.Ctx.Projects.Remember(m.H.Instance.Id, [new SonarProject("OPS", "Operations", null)]);
        vm.Refresh();
        Assert.All(vm.Cards, c => Assert.Equal(general, c.TestQuestion));

        m.Ctx.Projects.Remember(m.H.Instance.Id, [new SonarProject("OPS", "Operations", null), new SonarProject("SHOP", "Shop", null)]);
        vm.Refresh();
        Assert.All(vm.Cards, c => Assert.Equal(general + " or “Which rules cause the blocker and high security findings in SHOP?”", c.TestQuestion));
    }

    [Fact]
    public async Task Copy_prompt_puts_it_on_the_clipboard()
    {
        await using var m = new ManagerHarness();
        var vm = new ClientsViewModel(m.Ctx);
        var card = vm.Cards.Single(c => c.Kind == ClientKind.OpenCode);
        card.CopyPromptCommand!.Execute(null);
        Assert.Equal(card.Prompt, m.Dialogs.Clipboard);
    }

    [Fact]
    public async Task Opencode_servers_block_is_valid_and_duplicate_is_flagged()
    {
        await using var m = new ManagerHarness();
        var path = m.Ctx.Clients.OpenCodeConfig;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """
            { "mcp": { "servers": { "sonarqube": { "type": "local", "command": ["sonar-mcp.exe", "--stdio"] }, "other": { "type": "local" } } } }
            """);
        var state = m.Ctx.Clients.Detect(ClientKind.OpenCode);
        Assert.True(state.IsConfigured);
        Assert.Null(state.Warning);
        Assert.Equal("format 2.x", state.Detail);
        var card = new ClientsViewModel(m.Ctx).Cards.Single(c => c.Kind == ClientKind.OpenCode);
        Assert.Equal(("set up · format 2.x", "g"), (card.Status.Text, card.Status.Tone));

        File.WriteAllText(path, """
            { "mcp": { "sonarqube": { "type": "local", "command": ["sonar-mcp.exe", "--stdio"] }, "servers": { "sonarqube": { "type": "local", "command": ["sonar-mcp.exe", "--stdio"] } } } }
            """);
        Assert.Equal(ClientSetupService.OpenCodeDuplicateWarning, m.Ctx.Clients.Detect(ClientKind.OpenCode).Warning);
        card = new ClientsViewModel(m.Ctx).Cards.Single(c => c.Kind == ClientKind.OpenCode);
        Assert.Equal(("check", "y"), (card.Status.Text, card.Status.Tone));
        Assert.Equal(ClientSetupService.OpenCodeDuplicateWarning, card.Warning);
    }

    [Fact]
    public void Every_client_has_a_prompt()
    {
        using var dir = new TempDir();
        var s = Setup(dir);
        Assert.All(All, k => Assert.Contains("sonarqube", s.Prompt(k)));
    }
}
