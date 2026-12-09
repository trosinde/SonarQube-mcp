using SonarMcp.Core;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Permissions;
using SonarMcp.Core.Sonar;
using SonarMcp.Core.Tools;

namespace SonarMcp.Tests;

public sealed class WriteRightsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    private static ToolDefinition Synthetic(ToolGroup group) =>
        new("test_" + group, group, "", Schema.Create().Build(), _ => Task.FromResult(""));

    [Fact]
    public async Task Rights_come_from_transitions_of_one_open_finding()
    {
        var sonar = FakeSonar.Sample();
        for (var i = 0; i < sonar.Issues.Count; i++)
        {
            if (sonar.Issues[i].Project == "OPS")
            {
                sonar.Issues[i] = sonar.Issues[i] with { Transitions = ["confirm"] };
            }
        }

        sonar.Projects.Add(new SonarProject("SECRET", "Secret", null));
        sonar.Forbidden.Add("SECRET");

        var rights = await ConnectionTester.CheckRightsAsync(sonar, ["SHOP", "OPS", "LEGACY", "SECRET"], Now, TestContext.Current.CancellationToken);

        Assert.Equal(new ProjectRights("yes", "yes", Now), rights["SHOP"]);
        Assert.Equal(new ProjectRights("yes", "no", Now), rights["OPS"]);
        Assert.Equal(new ProjectRights("yes", "n/a", Now), rights["LEGACY"]);
        Assert.Equal(new ProjectRights("no", "no", Now), rights["SECRET"]);
        Assert.All(sonar.Queries, q => Assert.Equal(1, q.PageSize));
        Assert.All(sonar.Queries, q => Assert.True(q.WithTransitions));
    }

    [Fact]
    public void Untested_project_shows_unknown_and_restricts_nothing()
    {
        var i = new Instance { Name = "PROD", Url = Fake.Url };
        Assert.Equal(ProjectRights.Unknown, i.RightsFor("NEW"));
        var s = new PermissionSettings();
        s.Groups[ToolGroup.Status] = PermissionMode.Allowed;
        Assert.Equal(PermissionMode.Allowed, PermissionEvaluator.Evaluate(Synthetic(ToolGroup.Status), i, "NEW", s).Mode);
    }

    [Fact]
    public void Write_groups_are_blocked_until_switched_on_per_project()
    {
        var i = new Instance { Name = "PROD", Url = Fake.Url };
        var s = new PermissionSettings();
        Assert.Equal(PermissionMode.Blocked, PermissionEvaluator.Evaluate(Synthetic(ToolGroup.Status), i, "SHOP", s).Mode);
        Assert.Equal(PermissionMode.Blocked, PermissionEvaluator.Evaluate(Synthetic(ToolGroup.Comments), i, "SHOP", s).Mode);
        Assert.Equal(PermissionMode.Allowed, PermissionEvaluator.Evaluate(Synthetic(ToolGroup.Findings), i, "SHOP", s).Mode);

        s.ForProject(PermissionSettings.ProjectKey(i.Id, "SHOP")).Groups[ToolGroup.Status] = PermissionMode.Ask;
        Assert.Equal(PermissionMode.Ask, PermissionEvaluator.Evaluate(Synthetic(ToolGroup.Status), i, "SHOP", s).Mode);
        Assert.Equal(PermissionMode.Blocked, PermissionEvaluator.Evaluate(Synthetic(ToolGroup.Status), i, "OPS", s).Mode);
        Assert.Equal(PermissionMode.Blocked, PermissionEvaluator.Evaluate(Synthetic(ToolGroup.Comments), i, "SHOP", s).Mode);
    }

    [Fact]
    public void Write_no_blocks_status_but_not_comments()
    {
        var i = new Instance { Name = "PROD", Url = Fake.Url };
        i.ProjectRights["OPS"] = new ProjectRights("yes", "no", Now);
        var s = new PermissionSettings();
        s.Groups[ToolGroup.Comments] = PermissionMode.Allowed;
        s.Groups[ToolGroup.Status] = PermissionMode.Allowed;

        var status = PermissionEvaluator.Evaluate(Synthetic(ToolGroup.Status), i, "ops", s);
        Assert.Equal(PermissionMode.Blocked, status.Mode);
        Assert.Equal("Blocked for ops (token may not change the status – Administer Issues missing)", status.Reason);
        Assert.Equal(PermissionMode.Allowed, PermissionEvaluator.Evaluate(Synthetic(ToolGroup.Comments), i, "OPS", s).Mode);
    }

    [Fact]
    public void Read_no_blocks_every_tool()
    {
        var i = new Instance { Name = "PROD", Url = Fake.Url };
        i.ProjectRights["SECRET"] = new ProjectRights("no", "no", Now);
        var d = PermissionEvaluator.Evaluate(Synthetic(ToolGroup.Findings), i, "SECRET", new PermissionSettings());
        Assert.Equal(PermissionMode.Blocked, d.Mode);
        Assert.Equal(PermissionBlockKind.NoRight, d.Kind);
    }

    [Fact]
    public void Write_settings_have_defaults_and_round_trip()
    {
        using var dir = new TempDir();
        var defaults = ServerSettings.Load(dir.AppPaths);
        Assert.Equal(1000, defaults.MaxWriteFindings);
        Assert.Equal(15, defaults.PreviewMinutes);

        (defaults with { MaxWriteFindings = 250 }).Save(dir.AppPaths);
        var loaded = ServerSettings.Load(dir.AppPaths);
        Assert.Equal(250, loaded.MaxWriteFindings);
        Assert.Equal(15, loaded.PreviewMinutes);
        Assert.Equal(30, loaded.TimeoutSeconds);
    }

    [Fact]
    public void Rights_persist_in_instances_json()
    {
        using var dir = new TempDir();
        var store = new InstanceStore(dir.AppPaths, new FakeProtector());
        var i = new Instance { Name = "PROD", Url = Fake.Url };
        store.Save(i, null);
        store.Update(i.Id, x =>
        {
            x.ProjectRights["SHOP"] = new ProjectRights("yes", "yes", Now);
        });

        var loaded = new InstanceStore(dir.AppPaths, new FakeProtector()).Find("PROD")!;
        Assert.Equal(new ProjectRights("yes", "yes", Now), loaded.RightsFor("SHOP"));
    }
}
