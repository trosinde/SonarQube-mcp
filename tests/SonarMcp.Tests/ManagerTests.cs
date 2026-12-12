using System.Net;
using SonarMcp.Core;
using SonarMcp.Core.Audit;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Ipc;
using SonarMcp.Core.Permissions;
using SonarMcp.Core.Sonar;
using SonarMcp.Manager.Core.Clients;
using SonarMcp.Manager.Core.Services;
using SonarMcp.Manager.Core.ViewModels;

namespace SonarMcp.Tests;

public class ExpiryTests
{
    private static readonly DateOnly Today = new(2026, 12, 8);

    private static Instance With(int? days, int reminder = 7) => new()
    {
        Name = "PROD",
        ReminderDays = reminder,
        TokenExpiresAt = days is { } d ? new DateTimeOffset(Today.AddDays(d).ToDateTime(new TimeOnly(12, 0))) : null,
    };

    [Fact]
    public void Traffic_light_follows_expiry_and_reminder_days()
    {
        Assert.Equal(StatusLevel.Ok, ExpiryClassifier.Classify(With(null), Today).Level);
        Assert.Equal("no expiry", ExpiryClassifier.Classify(With(null), Today).ExpiryText);
        Assert.Equal(StatusLevel.Ok, ExpiryClassifier.Classify(With(30), Today).Level);
        Assert.Equal(StatusLevel.Warning, ExpiryClassifier.Classify(With(5), Today).Level);
        Assert.Equal("in 5 days", ExpiryClassifier.Classify(With(5), Today).ExpiryText);
        Assert.Equal(StatusLevel.Ok, ExpiryClassifier.Classify(With(5, reminder: 3), Today).Level);
        Assert.Equal(StatusLevel.Error, ExpiryClassifier.Classify(With(-1), Today).Level);
        Assert.Equal("expired", ExpiryClassifier.Classify(With(-1), Today).ExpiryText);
    }

    [Fact]
    public void Auth_failure_and_missing_token_are_red()
    {
        var i = With(30);
        i.LastAuthFailure = DateTimeOffset.UtcNow;
        Assert.Equal(("401", StatusLevel.Error), (ExpiryClassifier.Classify(i, Today).StatusText, ExpiryClassifier.Classify(i, Today).Level));
        Assert.Equal(ExpiryClassifier.NoToken, ExpiryClassifier.Classify(With(30), Today, tokenReadable: false).StatusText);
    }

    [Fact]
    public void Reminder_is_shown_once_a_day()
    {
        using var dir = new TempDir();
        var time = new ManualTime(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));
        var reminders = new ReminderScheduler(dir.AppPaths, time);
        var soon = new Instance { Id = "a", Name = "PROD", TokenExpiresAt = time.Now.AddDays(3) };
        var later = new Instance { Id = "b", Name = "TEST", TokenExpiresAt = time.Now.AddDays(60) };

        var due = reminders.Due([soon, later]);
        Assert.Equal("Token for PROD expires in 3 days", Assert.Single(due).Text);
        reminders.MarkShown(due.Select(d => d.Instance));
        Assert.Empty(reminders.Due([soon, later]));
        time.Now = time.Now.AddDays(1);
        Assert.Single(reminders.Due([soon, later]));
    }
}

public class ConnectionTesterTests
{
    [Fact]
    public async Task Success_stores_detection_and_clears_auth_failure()
    {
        await using var m = new ManagerHarness(configure: i => i.LastAuthFailure = DateTimeOffset.UnixEpoch);
        var result = await m.Ctx.Tester.TestAsync(m.H.Store.Find("PROD")!, ct: TestContext.Current.CancellationToken);

        Assert.True(result.Ok, result.Error);
        Assert.Equal("enterprise", result.Capabilities!.Edition);
        Assert.NotEmpty(result.Projects);
        var stored = m.H.Store.Find("PROD")!;
        Assert.Null(stored.LastAuthFailure);
        Assert.Equal("10.8.0.100206", stored.Detected!.Version);
    }

    [Fact]
    public async Task Rejected_token_is_recorded_and_never_echoed()
    {
        var http = new FakeHttp().On("api/server/version", "10.8.0.100206")
            .On("api/navigation/global", "{\"errors\":[{\"msg\":\"bad " + Fake.Token + "\"}]}", HttpStatusCode.Unauthorized);
        await using var m = new ManagerHarness(http);
        var result = await m.Ctx.Tester.TestAsync(m.H.Store.Find("PROD")!, ct: TestContext.Current.CancellationToken);

        Assert.False(result.Ok);
        Assert.Equal(SonarErrorKind.Unauthorized, result.ErrorKind);
        Assert.DoesNotContain(Fake.Token, result.Error);
        Assert.NotNull(m.H.Store.Find("PROD")!.LastAuthFailure);
    }

    [Fact]
    public async Task New_token_is_tested_without_saving()
    {
        await using var m = new ManagerHarness();
        var before = m.H.Store.Find("PROD")!;
        var result = await m.Ctx.Tester.TestAsync(before, "squ_new", persist: false, ct: TestContext.Current.CancellationToken);

        Assert.True(result.Ok);
        Assert.Contains(m.Http.Requests, r => r.Authorization == "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("squ_new:")));
        Assert.Equal(before.Detected, m.H.Store.Find("PROD")!.Detected);
    }
}

public class ManagerHostTests
{
    [Fact]
    public async Task Server_registers_and_approval_round_trips()
    {
        await using var m = new ManagerHarness();
        await using var channel = new ManagerChannel(new NamedPipeClientTransport(m.PipeName), TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(100));
        channel.SetClientName("claude-code");
        channel.Start();
        await Eventually.True(() => m.Host.Servers.Count == 1);
        Assert.Equal("claude-code", m.Host.Servers[0].ClientName);

        string? requested = null;
        m.Host.ApprovalRequested += (_, r) => requested = r.RequestId;
        var request = new ApprovalRequest { Client = "claude-code", Tool = "sonar_analyze_rule", Instance = "PROD", Projects = ["SHOP"], ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(2) };
        var answer = channel.RequestApprovalAsync(request, TestContext.Current.CancellationToken);
        await Eventually.True(() => requested is not null);
        Assert.Single(m.Host.PendingApprovals);

        Assert.True(await m.Host.RespondAsync(request.RequestId, approved: true));
        Assert.Equal(ApprovalOutcome.Approved, await answer);
        Assert.Empty(m.Host.PendingApprovals);
    }

    [Fact]
    public async Task Stop_and_resume_reach_the_servers()
    {
        await using var m = new ManagerHarness();
        await using var channel = new ManagerChannel(new NamedPipeClientTransport(m.PipeName), TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(100));
        channel.Start();
        await Eventually.True(() => m.Host.Servers.Count == 1);

        await m.Host.PauseAsync();
        await Eventually.True(() => channel.IsPaused);
        await m.Host.ResumeAsync();
        await Eventually.True(() => !channel.IsPaused);
    }
}

public class ClientSetupTests
{
    private static ManagerEnvironment Env(string root) => new()
    {
        LocalAppData = Path.Combine(root, "Local"),
        AppData = Path.Combine(root, "Roaming"),
        UserProfile = root,
        AppDirectory = Path.Combine(root, "Local", "SonarMcp", "current"),
    };

    [Fact]
    public void Write_keeps_other_entries_and_backs_up()
    {
        using var dir = new TempDir();
        var setup = new ClientSetupService(Env(dir.Path));
        Directory.CreateDirectory(Path.GetDirectoryName(setup.VsCodeUserConfig)!);
        File.WriteAllText(setup.VsCodeUserConfig, "{\n  // mine\n  \"servers\": {\n    \"other\": { \"type\": \"stdio\", \"command\": \"x\" }\n  }\n}\n");

        var result = setup.WriteVsCode();

        Assert.NotNull(result.BackupPath);
        var text = File.ReadAllText(setup.VsCodeUserConfig);
        Assert.Contains("// mine", text);
        Assert.Contains("\"other\"", text);
        Assert.True(setup.Detect(ClientKind.VsCode).IsConfigured);
        Assert.DoesNotContain("sonar.example", text);

        Assert.NotNull(setup.RemoveEntry(ClientKind.VsCode));
        text = File.ReadAllText(setup.VsCodeUserConfig);
        Assert.Contains("\"other\"", text);
        Assert.Contains("// mine", text);
        Assert.False(setup.Detect(ClientKind.VsCode).IsConfigured);
        Assert.Null(setup.RemoveEntry(ClientKind.VsCode));
    }

    [Fact]
    public void Claude_desktop_from_scratch()
    {
        using var dir = new TempDir();
        var setup = new ClientSetupService(Env(dir.Path));
        var result = setup.WriteClaudeDesktop();
        Assert.Null(result.BackupPath);
        Assert.True(setup.Detect(ClientKind.ClaudeDesktop).IsConfigured);
        Assert.Contains("\"sonarqube\"", File.ReadAllText(setup.ClaudeDesktopConfig));
    }

    [Fact]
    public void Broken_config_is_reported_and_not_changed()
    {
        using var dir = new TempDir();
        var setup = new ClientSetupService(Env(dir.Path));
        Directory.CreateDirectory(Path.GetDirectoryName(setup.ClaudeDesktopConfig)!);
        File.WriteAllText(setup.ClaudeDesktopConfig, "{ \"mcpServers\": ");
        Assert.NotNull(setup.Detect(ClientKind.ClaudeDesktop).Problem);
        Assert.Throws<ClientConfigException>(() => setup.WriteClaudeDesktop());
        Assert.Equal("{ \"mcpServers\": ", File.ReadAllText(setup.ClaudeDesktopConfig));
    }

    [Fact]
    public async Task Every_client_side_has_a_setup_prompt_to_copy()
    {
        await using var m = new ManagerHarness();
        var vm = new ClientsViewModel(m.Ctx);
        Assert.Equal(["Claude Code", "Claude Desktop", "Copilot CLI", "VS Code", "OpenCode"], vm.Cards.Select(c => c.Name));
        Assert.All(vm.Cards, c => Assert.Equal("not set up", c.Status.Text));
        foreach (var card in vm.Cards)
        {
            Assert.Equal(m.Ctx.Clients.Prompt(card.Kind!.Value), card.Prompt);
            Assert.Equal(ClientSetupService.PromptTarget(card.Kind.Value), card.PromptTarget);
            Assert.True(card.Actions[0].IsPrimary);
            card.CopyPromptCommand!.Execute(null);
            Assert.Equal(card.Prompt, m.Dialogs.Clipboard);
        }

        Assert.Contains("claude mcp add --scope user sonarqube", vm.Cards[0].Prompt);
        vm.Cards[0].Actions.Single(a => a.Text == "Copy command").Command.Execute(null);
        Assert.Equal(m.Ctx.Clients.ClaudeCodeCommand, m.Dialogs.Clipboard);
        vm.Cards[1].Actions[0].Command.Execute(null);
        Assert.Equal("set up", vm.Cards[1].Status.Text);
    }

    [Theory]
    [InlineData(@"C:\Users\max\AppData\Local\SonarMcp\current\sonar-mcp.exe", "/mnt/c/Users/max/AppData/Local/SonarMcp/current/sonar-mcp.exe")]
    [InlineData(@"D:\tools\sonar-mcp.exe", "/mnt/d/tools/sonar-mcp.exe")]
    public void Wsl_path(string windows, string wsl) => Assert.Equal(wsl, ClientSetupService.ToWslPath(windows));

    [Fact]
    public void Snippets_and_prompts_hold_no_secret()
    {
        using var dir = new TempDir();
        var setup = new ClientSetupService(Env(dir.Path));
        foreach (var kind in Enum.GetValues<ClientKind>())
        {
            Assert.Contains("sonar-mcp", setup.Snippet(kind));
            Assert.Contains("sonarqube", setup.Prompt(kind));
            Assert.DoesNotContain("token\"", setup.Snippet(kind), StringComparison.OrdinalIgnoreCase);
        }

        Assert.StartsWith("claude mcp add --scope user sonarqube -- ", setup.ClaudeCodeCommand);
        Assert.Contains(setup.WslExePath, setup.Snippet(ClientKind.OpenCodeWsl));
    }

    [Theory]
    [InlineData(ClientKind.ClaudeCode, "claude-code")]
    [InlineData(ClientKind.OpenCode, "opencode")]
    [InlineData(ClientKind.ClaudeDesktop, "claude-ai")]
    [InlineData(ClientKind.VsCode, "Visual Studio Code")]
    public void Handshake_names_match_their_client(ClientKind kind, string name)
    {
        Assert.True(ClientSetupService.Matches(kind, name));
        Assert.Equal(1, Enum.GetValues<ClientKind>().Count(k => ClientSetupService.Matches(k, name)));
    }

    [Fact]
    public void Remove_from_jsonc_keeps_the_rest_valid()
    {
        const string text = "{\n  \"a\": 1,\n  \"b\": { \"c\": 2, \"d\": 3 }\n}";
        Assert.Equal("{\n  \"b\": { \"c\": 2, \"d\": 3 }\n}", JsoncEditor.RemoveProperty(text, ["a"]));
        Assert.Equal("{\n  \"a\": 1,\n  \"b\": { \"c\": 2 }\n}", JsoncEditor.RemoveProperty(text, ["b", "d"]));
        Assert.Equal("{\n  \"a\": 1,\n  \"b\": { \"d\": 3 }\n}", JsoncEditor.RemoveProperty(text, ["b", "c"]));
        Assert.Equal(text, JsoncEditor.RemoveProperty(text, ["x", "y"]));
    }
}

public class OverviewViewModelTests
{
    [Fact]
    public async Task Figures_from_log_and_instance_rows()
    {
        await using var m = new ManagerHarness();
        m.Log("sonar_overview", AuditOutcome.Ok, "OK", cache: true);
        m.Log("sonar_findings_by_rule", AuditOutcome.Ok, "OK");
        m.Log("sonar_overview", AuditOutcome.Error, "401 token expired");

        var vm = new OverviewViewModel(m.Ctx);

        Assert.Equal(3, vm.CallsToday);
        Assert.Equal("33 % from cache", vm.CacheText);
        Assert.Equal(1, vm.Errors24h);
        Assert.Equal("401 token expired", vm.ErrorsHint);
        var row = Assert.Single(vm.Instances);
        Assert.Equal(("PROD", "sonar.example.local", "10.8 · Enterprise"), (row.Name, row.Host, row.Version));
        Assert.Equal("–", row.Projects);
        Assert.All(row.Features, f => Assert.True(f.Available));
        Assert.Equal("set up", vm.Clients.Single(c => c.Kind == ClientKind.ClaudeCode).Status.Text);
    }

    [Fact]
    public async Task Stop_toggles_and_token_hint()
    {
        await using var m = new ManagerHarness(configure: i => i.TokenExpiresAt = DateTimeOffset.Now.AddDays(3));
        var vm = new OverviewViewModel(m.Ctx);
        Assert.Equal("1 token expires soon", vm.InstancesHint);
        Assert.Equal(StatusLevel.Warning, vm.Instances[0].Status.Level);

        await vm.PauseCommand.ExecuteAsync();
        Assert.Equal("Resume", vm.PauseButtonText);
        Assert.True(m.Host.IsPaused);
        await vm.PauseCommand.ExecuteAsync();
        Assert.False(m.Host.IsPaused);
    }
}

public class InstancesViewModelTests
{
    [Fact]
    public async Task Token_is_never_shown_only_replaced()
    {
        await using var m = new ManagerHarness();
        var vm = new InstancesViewModel(m.Ctx);

        Assert.Equal("PROD", vm.Name);
        Assert.Equal("", vm.NewToken);
        Assert.DoesNotContain(Fake.Token, vm.TokenPlaceholder);
        Assert.StartsWith("stored", vm.TokenPlaceholder);

        vm.ReplaceTokenCommand.Execute(null);
        vm.NewToken = "squ_replaced";
        Assert.True(vm.Save());
        Assert.Equal("squ_replaced", m.H.Store.GetToken(m.H.Store.Find("PROD")!));
        Assert.Equal("", vm.NewToken);
    }

    [Fact]
    public async Task Plain_http_needs_the_tick()
    {
        await using var m = new ManagerHarness();
        var vm = new InstancesViewModel(m.Ctx);
        vm.Url = "http://sonar.example.local";
        Assert.False(vm.Save());
        Assert.Contains(m.Dialogs.Messages, x => x.Contains("Allow plain HTTP"));
        vm.AllowHttp = true;
        Assert.True(vm.Save());
        Assert.True(m.H.Store.Find("PROD")!.AllowHttp);
    }

    [Fact]
    public async Task Test_shows_capabilities_and_remembers_projects()
    {
        await using var m = new ManagerHarness();
        var vm = new InstancesViewModel(m.Ctx);
        await vm.TestCommand.ExecuteAsync();

        Assert.Equal(StatusLevel.Ok, vm.TestLevel);
        Assert.StartsWith("Server reachable", vm.TestHeadline);
        Assert.Contains(vm.TestLines, l => l.Label == "Severity model" && l.Value == "Blocker · High · Medium · Low · Info");
        Assert.NotNull(m.Ctx.Projects.Known(m.H.Instance.Id));
    }

    [Fact]
    public async Task Unsaved_changes_are_asked_before_leaving()
    {
        await using var m = new ManagerHarness();
        var main = new MainViewModel(m.Ctx);
        main.Navigate("instances");
        main.Instances.Url = "https://other.example.local";
        m.Dialogs.SaveAnswer = null;
        Assert.False(main.Navigate("log"));
        Assert.Same(main.Instances, main.Page);
        m.Dialogs.SaveAnswer = false;
        Assert.True(main.Navigate("log"));
        Assert.Equal(Fake.Url, m.H.Store.Find("PROD")!.Url);
    }

    [Fact]
    public async Task Remove_deletes_instance_and_token()
    {
        await using var m = new ManagerHarness();
        var vm = new InstancesViewModel(m.Ctx);
        vm.RemoveCommand.Execute(null);
        Assert.Empty(m.H.Store.GetAll());
        Assert.False(File.Exists(m.H.Paths.SecretFile(m.H.Instance.Id)));
        Assert.True(vm.IsEmpty);
    }
}

public class ProjectsViewModelTests
{
    [Fact]
    public async Task Counts_come_from_project_facets_only()
    {
        await using var m = new ManagerHarness();
        var counts = await m.Ctx.Projects.CountsAsync(m.H.Store.Find("PROD")!, ["SHOP", "OPS", "LEGACY"], TestContext.Current.CancellationToken);

        Assert.Equal(new ProjectCounts(4, 5), counts["SHOP"]);
        Assert.Equal(new ProjectCounts(1, 2), counts["OPS"]);
        Assert.Equal(new ProjectCounts(0, 0), counts["LEGACY"]);
        Assert.All(m.H.Sonar.Queries, q => Assert.Equal(1, q.PageSize));
        Assert.Equal(2, m.H.Sonar.Queries.Count);
    }

    [Fact]
    public async Task Matrix_in_fixed_order_with_tones()
    {
        await using var m = new ManagerHarness();
        var vm = new ProjectsViewModel(m.Ctx);
        await Eventually.True(() => vm.Projects.Count == 3 && vm.Matrix.Count > 0);
        vm.Selected = vm.Projects.First(p => p.Key == "SHOP");
        await Eventually.True(() => vm.Matrix.Count == 6 && vm.Branches.Count == 3);

        Assert.Equal(["Blocker", "High", "Medium", "Low", "Info", "Total"], vm.Matrix.Select(r => r.Severity));
        Assert.Equal(new MatrixCell("2", "r"), vm.Matrix[0].Cells[0]);
        Assert.Equal(new MatrixCell("0", "z"), vm.Matrix[0].Cells[1]);
        Assert.Equal("y", vm.Matrix[2].Cells[2].Tone);
        Assert.Equal("6", vm.Matrix[^1].Cells[3].Text);
        Assert.Equal(["main (default)", "develop", "PR #17"], vm.BranchChoices.Select(b => b.Text));
        Assert.Equal("4", vm.Projects.First(p => p.Key == "SHOP").Critical);

        vm.Branch = vm.BranchChoices[1];
        await Eventually.True(() => vm.Matrix.Count == 6 && vm.Matrix[^1].Cells[3].Text == "1");
    }

    [Fact]
    public async Task Hide_from_the_ai_and_open_in_sonarqube()
    {
        await using var m = new ManagerHarness();
        var vm = new ProjectsViewModel(m.Ctx);
        await Eventually.True(() => vm.Projects.Count == 3);
        vm.Selected = vm.Projects.First(p => p.Key == "OPS");
        vm.ToggleHiddenCommand.Execute(null);

        Assert.True(m.H.Store.Find("PROD")!.IsHidden("OPS"));
        Assert.True(vm.Selected!.IsHidden);
        Assert.Equal("Show to the AI", vm.HideButtonText);
        vm.OpenInSonarCommand.Execute(null);
        Assert.StartsWith(Fake.Url + "/project/issues?id=OPS", Assert.Single(m.Dialogs.OpenedUrls));
    }
}

public class PermissionsViewModelTests
{
    [Fact]
    public async Task Tree_levels_fixed_rows_and_project_exception()
    {
        await using var m = new ManagerHarness();
        await m.Ctx.Projects.LoadAsync(m.H.Store.Find("PROD")!, ct: TestContext.Current.CancellationToken);
        var vm = new PermissionsViewModel(m.Ctx);

        Assert.Equal(["System", "Overview", "Findings", "Comments", "Status"], vm.Roots.Select(r => r.Title));
        Assert.True(vm.Roots[0].IsFixed);
        Assert.Equal("always allowed", vm.Roots[0].FixedText);
        vm.Roots[0].Own = PermissionMode.Blocked;
        Assert.False(vm.IsDirty);
        Assert.False(vm.Roots[3].IsFixed);

        var analyze = vm.Find(ToolGroup.Findings, "sonar_analyze_rule")!;
        Assert.Equal("sends source code", analyze.Note);
        var project = vm.Find(ToolGroup.Findings, "sonar_analyze_rule", "PROD", "SHOP")!;
        Assert.Equal("read", project.Right!.Text);
        Assert.True(project.IsInherited);

        project.IsBlocked = true;
        Assert.True(vm.IsDirty);
        Assert.Equal("exception", project.Hint);
        Assert.True(vm.Save());
        var saved = m.H.Permissions.Get();
        Assert.Equal(PermissionMode.Blocked, saved.Projects[PermissionSettings.ProjectKey(m.H.Instance.Id, "SHOP")].Tools["sonar_analyze_rule"]);

        project = vm.Find(ToolGroup.Findings, "sonar_analyze_rule", "PROD", "SHOP")!;
        project.ResetCommand.Execute(null);
        Assert.True(project.IsInherited);
        Assert.Equal("as group", project.Hint);
    }

    [Fact]
    public async Task Instance_block_is_inherited_by_its_projects()
    {
        await using var m = new ManagerHarness();
        await m.Ctx.Projects.LoadAsync(m.H.Store.Find("PROD")!, ct: TestContext.Current.CancellationToken);
        var vm = new PermissionsViewModel(m.Ctx);
        vm.Find(ToolGroup.Overview, null, "PROD")!.IsAsk = true;

        var p = vm.Find(ToolGroup.Overview, "sonar_overview", "PROD", "OPS")!;
        Assert.True(p.IsAsk);
        Assert.True(p.IsInherited);
        Assert.Equal("as instance", p.Hint);
    }

    [Fact]
    public async Task Write_rows_show_mode_right_and_effective_result()
    {
        await using var m = new ManagerHarness(configure: i =>
        {
            i.ProjectRights["SHOP"] = new ProjectRights("yes", "yes", DateTimeOffset.UnixEpoch);
            i.ProjectRights["OPS"] = new ProjectRights("yes", "no", DateTimeOffset.UnixEpoch);
        });
        await m.Ctx.Projects.LoadAsync(m.H.Store.Find("PROD")!, ct: TestContext.Current.CancellationToken);
        var vm = new PermissionsViewModel(m.Ctx);

        var shop = vm.Find(ToolGroup.Status, null, "PROD", "SHOP")!;
        var ops = vm.Find(ToolGroup.Status, null, "PROD", "OPS")!;
        var legacy = vm.Find(ToolGroup.Status, null, "PROD", "LEGACY")!;
        Assert.Equal(PermissionMode.Blocked, shop.Mode);
        Assert.Equal("Blocked", shop.Effective);
        Assert.Equal("write", shop.Right!.Text);
        Assert.Equal("read only", ops.Right!.Text);
        Assert.Equal("unknown", legacy.Right!.Text);
        Assert.Null(vm.Find(ToolGroup.Findings, null, "PROD", "SHOP")!.Effective);

        shop.IsAsk = true;
        ops.IsAllowed = true;
        vm.Find(ToolGroup.Comments, null, "PROD", "OPS")!.IsAsk = true;
        Assert.True(vm.IsDirty);
        Assert.Equal("Ask", shop.Effective);
        Assert.Equal("Blocked · no right", ops.Effective);
        Assert.Equal("Ask", vm.Find(ToolGroup.Comments, null, "PROD", "OPS")!.Effective);
        Assert.Equal("Blocked", vm.Find(ToolGroup.Comments, null, "PROD", "SHOP")!.Effective);

        vm.MaxWriteFindings = 250;
        Assert.True(vm.Save());
        var saved = m.H.Permissions.Get().Projects[PermissionSettings.ProjectKey(m.H.Store.Find("PROD")!.Id, "SHOP")];
        Assert.Equal(PermissionMode.Ask, saved.Groups[ToolGroup.Status]);
        Assert.Equal(250, ServerSettings.Load(m.H.Paths).MaxWriteFindings);
        Assert.Equal("Ask", vm.Find(ToolGroup.Status, null, "PROD", "SHOP")!.Effective);
    }

    [Fact]
    public async Task Hidden_project_has_no_access()
    {
        await using var m = new ManagerHarness(configure: i => i.HiddenProjects.Add("LEGACY"));
        var vm = new PermissionsViewModel(m.Ctx);
        var p = vm.Find(ToolGroup.Overview, null, "PROD", "LEGACY")!;
        Assert.Equal(new Pill("no access", StatusLevel.Error, "Marked not visible on the Projects page"), p.Right);
    }
}

public class LogViewModelTests
{
    [Fact]
    public async Task Filters_summary_and_pending_collapse()
    {
        await using var m = new ManagerHarness();
        var now = DateTimeOffset.UtcNow;
        m.Log("sonar_overview", AuditOutcome.Ok, "OK", at: now.AddMinutes(-5), cache: true, findings: 4812);
        m.Log("sonar_analyze_rule", AuditOutcome.Pending, "waiting for approval", at: now.AddMinutes(-3), requestId: "r1");
        m.Log("sonar_analyze_rule", AuditOutcome.Denied, "denied", at: now.AddMinutes(-2), requestId: "r1");
        m.Log("sonar_overview", AuditOutcome.Error, "401 token expired", client: "opencode", at: now.AddMinutes(-1));
        m.Log("sonar_overview", AuditOutcome.Ok, "OK", at: now.AddDays(-3));

        var vm = new LogViewModel(m.Ctx);
        Assert.Equal(3, vm.Rows.Count);
        Assert.Equal("3 calls · 50 % from cache · avg. 0.4 s", vm.Summary);
        Assert.Equal("OK · cache", vm.Rows[^1].Result.Text);
        Assert.Equal("4 812", vm.Rows[^1].Findings);
        Assert.Equal("PROD · SHOP", vm.Rows[0].Scope);

        vm.Period = "7 days";
        Assert.Equal(4, vm.Rows.Count);
        vm.ResultFilter = "Denied / blocked";
        Assert.Equal("denied", Assert.Single(vm.Rows).Result.Text);
        vm.ResultFilter = LogViewModel.AllResults;
        vm.ClientFilter = "opencode";
        Assert.Single(vm.Rows);
        Assert.Contains("claude-code", vm.ClientFilters);
    }

    [Fact]
    public async Task Clear_cache_deletes_rule_texts()
    {
        await using var m = new ManagerHarness();
        Directory.CreateDirectory(m.H.Paths.RuleCacheDirectory);
        File.WriteAllText(Path.Combine(m.H.Paths.RuleCacheDirectory, "x.json"), "{}");
        var vm = new LogViewModel(m.Ctx);
        await vm.ClearCacheCommand.ExecuteAsync();
        Assert.Empty(Directory.GetFiles(m.H.Paths.RuleCacheDirectory));
        Assert.Contains(m.Dialogs.Messages, x => x.Contains("1 rule texts"));
    }

    /// <summary>Accepts AX1–AX3 in FakeSonar and records job j-0419 with its audit record.</summary>
    private static async Task<SonarMcp.Core.Writes.WriteJob> AcceptedJobAsync(ManagerHarness m)
    {
        var sonar = m.H.Sonar;
        var keys = new[] { "AX1", "AX2", "AX3" };
        var before = sonar.Issues.Where(i => keys.Contains(i.Key)).ToDictionary(i => i.Key);
        await sonar.BulkChangeAsync(keys, sonar.Capabilities.AcceptTransition, "[AI-assisted review] reviewed", TestContext.Current.CancellationToken);
        var job = new SonarMcp.Core.Writes.WriteJob
        {
            JobId = "j-0419",
            Time = DateTimeOffset.UtcNow.AddMinutes(-5),
            Client = "claude-code",
            Tool = "sonar_set_status",
            InstanceId = m.H.Instance.Id,
            Instance = m.H.Instance.Name,
            Action = "accept",
            Transition = sonar.Capabilities.AcceptTransition,
            PreviewId = "p-1a2b3c4d",
            Rule = "java:S2077",
            Findings =
            [
                .. keys.Select(k => new SonarMcp.Core.Writes.JobFinding(k, "SHOP", "done", null, before[k].Status, before[k].Resolution)),
                new SonarMcp.Core.Writes.JobFinding("AX9", "SHOP", "skipped", "changed since the dry run"),
            ],
        };
        new SonarMcp.Core.Writes.JobStore(m.H.Paths).Save(job);
        m.H.Audit.Append(new AuditRecord { Time = job.Time.AddMinutes(-1), Client = "claude-code", Tool = "sonar_set_status", Instance = "PROD", Project = "SHOP", Outcome = AuditOutcome.Ok, Result = "OK", Step = "dry run", PreviewId = job.PreviewId, Findings = 4 });
        m.H.Audit.Append(new AuditRecord { Time = job.Time, Client = "claude-code", Tool = "sonar_set_status", Instance = "PROD", Project = "SHOP", Outcome = AuditOutcome.Ok, Result = "OK", Step = "execute", PreviewId = job.PreviewId, JobId = job.JobId, RequestId = "r-1", IsWrite = true, Findings = 4, Done = 3, Skipped = 1, Failed = 0 });
        return job;
    }

    [Fact]
    public async Task Write_jobs_filter_and_details_show_result_per_finding()
    {
        await using var m = new ManagerHarness();
        await AcceptedJobAsync(m);
        m.Log("sonar_overview", AuditOutcome.Ok, "OK");

        var vm = new LogViewModel(m.Ctx);
        vm.ResultFilter = LogViewModel.WriteJobs;
        Assert.Equal(2, vm.Rows.Count);
        vm.SelectedRow = vm.Rows.First(r => r.JobId == "j-0419");
        var job = Assert.IsType<JobDetails>(vm.SelectedJob);
        Assert.Equal("accept 4 findings in SHOP · job j-0419", job.Title);
        Assert.Contains(job.Details, d => d.Label == "Preview" && d.Value.StartsWith("p-1a2b3c4d · dry run", StringComparison.Ordinal));
        Assert.Contains(job.Details, d => d.Label == "Approval" && d.Value == "asked · allowed");
        Assert.Contains(job.Details, d => d.Label == "Result" && d.Value == "3 done, 1 skipped, 0 failed");
        var skipped = job.Findings[0];
        Assert.Equal(("AX9", "skipped", "changed since the dry run"), (skipped.Key, skipped.Result.Text, skipped.Reason));
        Assert.Equal("Undo – reopen 3", job.UndoText);
    }

    [Fact]
    public async Task Undo_reopens_findings_still_accepted_as_new_job_and_marks_the_old_one()
    {
        await using var m = new ManagerHarness();
        await AcceptedJobAsync(m);
        // Someone reopened AX3 in SonarQube in the meantime: the Undo leaves it alone.
        await m.H.Sonar.DoTransitionAsync("AX3", "reopen", TestContext.Current.CancellationToken);
        m.H.Sonar.Writes.Clear();

        var vm = new LogViewModel(m.Ctx);
        vm.SelectedRow = vm.Rows.First(r => r.JobId == "j-0419");
        await vm.UndoCommand.ExecuteAsync();

        Assert.Contains(m.Dialogs.Messages, x => x.StartsWith("confirm: Reopen 2 findings of job j-0419 in PROD?", StringComparison.Ordinal) && x.Contains("1 finding(s) changed since the job"));
        var write = Assert.Single(m.H.Sonar.Writes);
        Assert.Equal(("bulk_change", "reopen", "[AI-assisted review] Undo of job j-0419"), (write.Kind, write.Transition, write.Comment));
        Assert.Equal(["AX1", "AX2"], write.Keys);
        Assert.All(m.H.Sonar.Issues.Where(i => i.Key is "AX1" or "AX2"), i => Assert.Null(i.Resolution));

        var store = new SonarMcp.Core.Writes.JobStore(m.H.Paths);
        var old = store.Get("j-0419")!;
        var undo = store.Get(old.UndoneBy!)!;
        Assert.Equal(("undo", "SonarQube MCP Manager", "j-0419", 2), (undo.Step, undo.Client, undo.UndoOf, undo.Done));
        Assert.False(old.CanUndo);
        var record = m.H.Audit.Read(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddMinutes(1)).Single(r => r.Step == "undo");
        Assert.Equal((undo.JobId, 2, "SonarQube MCP Manager"), (record.JobId, record.Done, record.Client));

        Assert.Contains(vm.Rows, r => r.JobId == "j-0419" && r.Result.Text.EndsWith("· undone", StringComparison.Ordinal));
        Assert.Contains(m.Dialogs.Messages, x => x.StartsWith("info: Undo of job j-0419: 2 done, 0 skipped, 0 failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Undo_does_nothing_when_declined_and_comment_jobs_have_no_undo()
    {
        await using var m = new ManagerHarness();
        await AcceptedJobAsync(m);
        m.H.Sonar.Writes.Clear();
        m.Dialogs.ConfirmAnswer = false;

        var vm = new LogViewModel(m.Ctx);
        vm.SelectedRow = vm.Rows.First(r => r.JobId == "j-0419");
        await vm.UndoCommand.ExecuteAsync();
        Assert.Empty(m.H.Sonar.Writes);
        Assert.Null(new SonarMcp.Core.Writes.JobStore(m.H.Paths).Get("j-0419")!.UndoneBy);

        var comment = new SonarMcp.Core.Writes.WriteJob { JobId = "j-c1", Action = "comment", Findings = [new("AX4", "SHOP", "done")] };
        Assert.Null(LogViewModel.Details(comment, []).UndoText);
    }

}

public class SetupWizardTests
{
    [Fact]
    public async Task Next_needs_a_passed_test_then_saves_instance_token_and_hidden_projects()
    {
        await using var m = new ManagerHarness();
        var vm = new SetupWizardViewModel(m.Ctx, new ClientsViewModel(m.Ctx));
        vm.StartNew();
        vm.Url = "https://sonar-test.example.local";
        Assert.Equal("SONAR-TEST", vm.Name);
        vm.Token = "squ_wizard";
        Assert.False(vm.NextCommand.CanExecute(null));

        await vm.TestCommand.ExecuteAsync();
        Assert.True(vm.TestPassed, vm.TestText);
        Assert.Contains("10.8 · Enterprise", vm.TestText);
        vm.NextCommand.Execute(null);
        Assert.True(vm.IsProjectsStep);
        Assert.NotEmpty(vm.Projects);

        vm.Projects[0].Visible = false;
        vm.NextCommand.Execute(null);
        Assert.True(vm.IsClientsStep);
        var saved = m.H.Store.Find("SONAR-TEST")!;
        Assert.Equal([vm.Projects[0].Key], saved.HiddenProjects);
        Assert.Equal("squ_wizard", m.H.Store.GetToken(saved));
        Assert.Equal("", vm.Token);
        Assert.False(saved.IsDefault);

        vm.NextCommand.Execute(null);
        Assert.True(vm.IsDoneStep);
        Assert.Contains("SONAR-TEST is ready", vm.DoneText);
    }

    [Fact]
    public async Task Duplicate_name_is_refused_before_testing()
    {
        await using var m = new ManagerHarness();
        var vm = new SetupWizardViewModel(m.Ctx, new ClientsViewModel(m.Ctx));
        vm.StartNew();
        vm.Url = Fake.Url;
        vm.Name = "prod";
        vm.Token = "x";
        await vm.TestCommand.ExecuteAsync();
        Assert.Equal(StatusLevel.Error, vm.TestLevel);
        Assert.Empty(m.Http.Requests);
    }
}

public class ApprovalViewModelTests
{
    [Fact]
    public void Headline_details_and_countdown()
    {
        var time = new ManualTime(new DateTimeOffset(2026, 12, 8, 14, 32, 0, TimeSpan.Zero));
        var request = new ApprovalRequest
        {
            Client = "Claude Code",
            Tool = "sonar_analyze_rule",
            Instance = "PROD",
            Projects = ["SHOP"],
            CreatedAt = time.Now,
            ExpiresAt = time.Now.AddMinutes(2),
        };
        var settings = new PermissionSettings();
        settings.Tools["sonar_analyze_rule"] = PermissionMode.Ask;
        var vm = new ApprovalViewModel(request, settings, "id", time);

        Assert.Equal("Claude Code wants to analyze findings with their code in SHOP", vm.Headline);
        Assert.Contains(vm.Details, d => d is { Label: "Why asked", Value: "Tool set to Ask on Tools & permissions" });
        Assert.Contains(vm.Details, d => d.Label == "Data sent" && d.Value.Contains("code snippets"));
        Assert.Equal("Denied automatically in 2:00", vm.Remaining);
        time.Now = time.Now.AddSeconds(36);
        vm.Tick();
        Assert.Equal("Denied automatically in 1:24", vm.Remaining);
        time.Now = time.Now.AddMinutes(5);
        vm.Tick();
        Assert.True(vm.IsExpired);
    }

    [Fact]
    public void Write_approval_shows_action_count_comment_and_findings()
    {
        var time = new ManualTime(new DateTimeOffset(2026, 12, 8, 14, 32, 0, TimeSpan.Zero));
        var request = new ApprovalRequest
        {
            Client = "Claude Code",
            Tool = "sonar_set_status",
            Instance = "PROD",
            Projects = ["SHOP"],
            FindingCount = 19,
            Title = "Claude Code wants to accept 19 findings in SHOP",
            CreatedAt = time.Now,
            ExpiresAt = time.Now.AddMinutes(2),
            Write = new WriteApproval
            {
                Action = "accept",
                ButtonText = "accept 19",
                Count = 19,
                Rule = "java:S2077",
                PreviewId = "p-7f3a91c2",
                PreviewAt = time.Now.AddMinutes(-1),
                ChangedSince = 1,
                Comment = "[AI-assisted review] internal endpoint",
                First = Enumerable.Range(1, 10).Select(n => new ApprovalFinding($"AX{n}", "src/Db.java", n, "HIGH", "OPEN")).ToList(),
            },
        };
        var vm = new ApprovalViewModel(request, new PermissionSettings(), "id", time);

        Assert.True(vm.IsWrite);
        Assert.Equal("Claude Code wants to accept 19 findings in SHOP", vm.Headline);
        Assert.Equal("Allow – accept 19", vm.AllowText);
        Assert.Equal("[AI-assisted review] internal endpoint", vm.Comment);
        Assert.Equal(10, vm.Findings.Count);
        Assert.Contains(vm.Details, d => d is { Label: "Rule", Value: "java:S2077" });
        Assert.Contains(vm.Details, d => d is { Label: "Findings", Value: "19 (first 10 below)" });
        Assert.Contains(vm.Details, d => d.Label == "Preview" && d.Value.StartsWith("p-7f3a91c2 · dry run", StringComparison.Ordinal) && d.Value.EndsWith("1 changed since (will be skipped)", StringComparison.Ordinal));
        Assert.Contains(vm.Details, d => d is { Label: "Why asked", Value: "Ask is the default for this group" });
    }
}

public class MainViewModelTests
{
    [Fact]
    public async Task Tray_status_and_autostart()
    {
        await using var m = new ManagerHarness(configure: i => i.TokenExpiresAt = DateTimeOffset.Now.AddDays(5));
        var vm = new MainViewModel(m.Ctx);

        Assert.Equal(["Overview", "Instances & tokens", "Projects", "Tools & permissions", "MCP clients", "Log"], vm.NavItems.Select(n => n.Title));
        Assert.Equal(StatusLevel.Warning, vm.OverallLevel);
        Assert.Equal("token in 5 days", Assert.Single(vm.TrayInstances).Status.Text);
        Assert.Equal("no client active", vm.TrayStatus);

        vm.SetAutostart(true);
        Assert.Equal($"\"{m.Env.ManagerExePath}\" --minimized", m.RunKey.Values[AutostartService.ValueName]);
        Assert.True(vm.Autostart);

        await vm.StopAllCommand.ExecuteAsync();
        Assert.Equal("Resume all server instances", vm.StopMenuText);

        string? shown = "none";
        vm.ApprovalShowRequested += (_, id) => shown = id;
        vm.Navigate("approval", "r1");
        Assert.Equal("r1", shown);
        vm.Navigate("wizard");
        Assert.Same(vm.Wizard, vm.Page);
        Assert.Equal("instances", vm.Current.Key);
    }
}
