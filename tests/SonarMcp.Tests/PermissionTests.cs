using SonarMcp.Core;
using SonarMcp.Core.Audit;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Ipc;
using SonarMcp.Core.Permissions;
using SonarMcp.Core.Tools;

namespace SonarMcp.Tests;

public sealed class PermissionTests
{
    private static ToolDefinition Tool(string name) => ToolCatalog.Find(name)!;

    [Fact]
    public void Defaults_read_allowed_and_system_always_allowed()
    {
        var s = new PermissionSettings();
        Assert.Equal(PermissionMode.Allowed, PermissionEvaluator.Resolve(s, Tool("sonar_overview"), null, null).Mode);
        s.Groups[ToolGroup.System] = PermissionMode.Blocked;
        Assert.Equal(PermissionMode.Allowed, PermissionEvaluator.Evaluate(Tool("ping"), null, null, s).Mode);
        Assert.Equal(PermissionMode.Blocked, PermissionSettings.DefaultFor(ToolGroup.Status));
        Assert.Equal(PermissionMode.Blocked, PermissionSettings.DefaultFor(ToolGroup.Comments));
    }

    [Fact]
    public void Deepest_level_wins()
    {
        var i = new Instance { Id = "i1", Name = "PROD", Url = Fake.Url };
        var s = new PermissionSettings();
        var tool = Tool("sonar_analyze_rule");
        s.Groups[ToolGroup.Findings] = PermissionMode.Ask;
        Assert.Equal((PermissionMode.Ask, ModeSource.Group), PermissionEvaluator.Resolve(s, tool, i.Id, "SHOP"));
        s.Tools[tool.Name] = PermissionMode.Allowed;
        Assert.Equal((PermissionMode.Allowed, ModeSource.Tool), PermissionEvaluator.Resolve(s, tool, i.Id, "SHOP"));
        s.ForInstance(i.Id).Groups[ToolGroup.Findings] = PermissionMode.Blocked;
        Assert.Equal((PermissionMode.Blocked, ModeSource.InstanceGroup), PermissionEvaluator.Resolve(s, tool, i.Id, "SHOP"));
        s.ForInstance(i.Id).Tools[tool.Name] = PermissionMode.Ask;
        Assert.Equal((PermissionMode.Ask, ModeSource.InstanceTool), PermissionEvaluator.Resolve(s, tool, i.Id, "SHOP"));
        s.ForProject(PermissionSettings.ProjectKey(i.Id, "SHOP")).Groups[ToolGroup.Findings] = PermissionMode.Allowed;
        Assert.Equal((PermissionMode.Allowed, ModeSource.ProjectGroup), PermissionEvaluator.Resolve(s, tool, i.Id, "SHOP"));
        s.ForProject(PermissionSettings.ProjectKey(i.Id, "SHOP")).Tools[tool.Name] = PermissionMode.Blocked;
        Assert.Equal((PermissionMode.Blocked, ModeSource.ProjectTool), PermissionEvaluator.Resolve(s, tool, i.Id, "SHOP"));
        Assert.Equal((PermissionMode.Ask, ModeSource.InstanceTool), PermissionEvaluator.Resolve(s, tool, i.Id, "OPS"));
    }

    [Fact]
    public void Hidden_project_refuses_every_tool()
    {
        var i = new Instance { Name = "PROD", Url = Fake.Url, HiddenProjects = ["SHOP"] };
        var d = PermissionEvaluator.Evaluate(Tool("sonar_overview"), i, "SHOP", new PermissionSettings());
        Assert.Equal(PermissionMode.Blocked, d.Mode);
        Assert.Equal(PermissionBlockKind.NotVisible, d.Kind);
    }

    [Fact]
    public async Task Tool_blocked_globally_is_not_listed_and_not_sent_to_sonarqube()
    {
        using var h = new Harness();
        h.Permissions.Update(s => s.Tools["sonar_get_finding"] = PermissionMode.Blocked);
        Assert.DoesNotContain(h.Executor.VisibleTools(), t => t.Name == "sonar_get_finding");

        var text = await h.Error("sonar_get_finding", new { findingKey = "AX1" });
        Assert.Equal("Tool blocked.", text);
        Assert.Empty(h.Sonar.Queries);
        Assert.Equal(AuditOutcome.Blocked, h.Records().Single().Outcome);
    }

    [Fact]
    public async Task Tool_blocked_for_some_projects_names_them_in_its_description()
    {
        using var h = new Harness();
        h.Permissions.Update(s => s.ForProject(PermissionSettings.ProjectKey(h.Instance.Id, "OPS")).Tools["sonar_overview"] = PermissionMode.Blocked);
        var tool = h.Executor.VisibleTools().Single(t => t.Name == "sonar_overview");
        Assert.EndsWith("Not available for projects: OPS.", tool.Description);
    }

    [Fact]
    public async Task Project_override_keeps_a_globally_blocked_tool_usable_there()
    {
        using var h = new Harness();
        h.Permissions.Update(s =>
        {
            s.Groups[ToolGroup.Overview] = PermissionMode.Blocked;
            s.ForProject(PermissionSettings.ProjectKey(h.Instance.Id, "SHOP")).Groups[ToolGroup.Overview] = PermissionMode.Allowed;
        });
        Assert.Contains(h.Executor.VisibleTools(), t => t.Name == "sonar_overview");
        var (summary, _) = await h.Ok("sonar_overview");
        Assert.StartsWith("1 project,", summary);
    }

    [Fact]
    public async Task Ask_without_manager_is_denied_at_once()
    {
        using var h = new Harness();
        h.Permissions.Update(s => s.Groups[ToolGroup.Overview] = PermissionMode.Ask);
        var text = await h.Error("sonar_overview");
        Assert.StartsWith(ToolExecutor.NoManagerText, text);
        Assert.Empty(h.Sonar.Queries);
        var records = h.Records();
        Assert.Equal(AuditOutcome.Pending, records[0].Outcome);
        Assert.Equal("waiting for approval", records[0].Result);
        Assert.Equal(AuditOutcome.Denied, records[1].Outcome);
    }

    [Fact]
    public async Task Ask_approved_runs_once_for_all_projects()
    {
        var manager = new FakeManager(ApprovalOutcome.Approved);
        using var h = new Harness(manager: manager);
        h.Permissions.Update(s => s.Groups[ToolGroup.Overview] = PermissionMode.Ask);
        var (summary, _) = await h.Ok("sonar_overview");
        Assert.StartsWith("3 projects", summary);
        var request = Assert.Single(manager.Requests);
        Assert.Equal("Claude Code wants to run sonar_overview in SHOP, OPS, LEGACY", request.Title);
        Assert.Equal("PROD", request.Instance);
    }

    [Fact]
    public async Task Ask_denied_says_so()
    {
        using var h = new Harness(manager: new FakeManager(ApprovalOutcome.Denied));
        h.Permissions.Update(s => s.Tools["sonar_findings_by_rule"] = PermissionMode.Ask);
        Assert.Equal("Denied by the user.", await h.Error("sonar_findings_by_rule"));
    }

    [Fact]
    public async Task Paused_server_refuses_calls()
    {
        var manager = new FakeManager(ApprovalOutcome.Approved) { IsPaused = true };
        using var h = new Harness(manager: manager);
        Assert.StartsWith("Paused by the user", await h.Error("sonar_overview"));
    }
}
