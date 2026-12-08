using SonarMcp.Core.Permissions;

namespace SonarMcp.Tests;

public sealed class OverviewTests
{
    [Fact]
    public async Task Matrix_per_project_and_total_without_transferring_findings()
    {
        using var h = new Harness();
        var (summary, body) = await h.Ok("sonar_overview");

        Assert.Equal("3 projects, 8 open findings; most severe: Security × BLOCKER 3", summary);
        var shop = body["projects"]!.AsArray().Single(p => p!["key"]!.GetValue<string>() == "SHOP")!;
        Assert.Equal(2, shop["matrix"]!["Security"]!["BLOCKER"]!.GetValue<long>());
        Assert.Equal(1, shop["matrix"]!["Security"]!["HIGH"]!.GetValue<long>());
        Assert.Equal(3, shop["matrix"]!["Security"]!["total"]!.GetValue<long>());
        Assert.Equal(2, shop["matrix"]!["Maintainability"]!["total"]!.GetValue<long>());
        Assert.Equal("Web Shop", shop["name"]!.GetValue<string>());
        Assert.Equal(3, body["total"]!["Security"]!["BLOCKER"]!.GetValue<long>());
        Assert.Equal("mqr", body["severityModel"]!.GetValue<string>());

        // three facet-only searches per analysed project, page size 1
        Assert.Equal(6, h.Sonar.Queries.Count);
        Assert.All(h.Sonar.Queries, q => Assert.Equal(1, q.PageSize));
    }

    [Fact]
    public async Task Project_without_analysis_gets_a_note_not_an_error()
    {
        using var h = new Harness();
        var (_, body) = await h.Ok("sonar_overview", new { projects = new[] { "LEGACY" } });
        var legacy = body["projects"]![0]!;
        Assert.Equal("not analysed yet", legacy["note"]!.GetValue<string>());
        Assert.Empty(h.Sonar.Queries);
    }

    [Fact]
    public async Task Second_call_is_served_from_the_cache()
    {
        using var h = new Harness();
        await h.Ok("sonar_overview");
        var queries = h.Sonar.Queries.Count;
        await h.Ok("sonar_overview");
        Assert.Equal(queries, h.Sonar.Queries.Count);
        Assert.Equal(1, h.Sonar.ProjectSearches);
        Assert.True(h.Records()[^1].CacheHit);
    }

    [Fact]
    public async Task Search_text_selects_projects()
    {
        using var h = new Harness();
        var (summary, body) = await h.Ok("sonar_overview", new { projects = "shop" });
        Assert.StartsWith("1 project,", summary);
        Assert.Equal("SHOP", body["projects"]![0]!["key"]!.GetValue<string>());
    }

    [Fact]
    public async Task Unknown_project_lists_known_ones()
    {
        using var h = new Harness();
        var text = await h.Error("sonar_overview", new { projects = new[] { "NOPE", "ALSO" } });
        Assert.Contains("Unknown project “NOPE”, “ALSO”", text);
        Assert.Contains("SHOP", text);
    }

    [Fact]
    public async Task Hidden_project_is_left_out_and_refused_by_name()
    {
        using var h = new Harness(configure: i => i.HiddenProjects.Add("OPS"));
        var (_, body) = await h.Ok("sonar_overview");
        Assert.DoesNotContain(body["projects"]!.AsArray(), p => p!["key"]!.GetValue<string>() == "OPS");

        var text = await h.Error("sonar_overview", new { projects = new[] { "OPS" } });
        Assert.StartsWith("no access", text);
    }

    [Fact]
    public async Task Blocked_project_drops_out_and_is_named()
    {
        using var h = new Harness();
        h.Permissions.Update(s => s.ForProject(PermissionSettings.ProjectKey(h.Instance.Id, "OPS")).Groups[Core.ToolGroup.Overview] = PermissionMode.Blocked);
        var (_, body) = await h.Ok("sonar_overview");
        Assert.DoesNotContain(body["projects"]!.AsArray(), p => p!["key"]!.GetValue<string>() == "OPS");
        Assert.Contains(body["notes"]!.AsArray(), n => n!.GetValue<string>() == "OPS: Blocked for OPS");
    }

    [Fact]
    public async Task Branch_is_evaluated_and_named()
    {
        using var h = new Harness();
        var (summary, body) = await h.Ok("sonar_overview", new { projects = new[] { "SHOP" }, branch = "develop" });
        Assert.EndsWith("(branch develop)", summary);
        Assert.Equal(1, body["totalFindings"]!.GetValue<long>());
    }

    [Fact]
    public async Task Unknown_branch_lists_the_branches()
    {
        using var h = new Harness();
        var text = await h.Error("sonar_overview", new { projects = new[] { "SHOP" }, branch = "nope" });
        Assert.Equal("Branch “nope” not found in SHOP. Branches: main, develop.", text);
    }

    [Fact]
    public async Task All_branches_give_one_matrix_per_branch()
    {
        using var h = new Harness();
        var (_, body) = await h.Ok("sonar_overview", new { projects = new[] { "SHOP" }, branches = new[] { "all" } });
        var shop = body["projects"]![0]!;
        Assert.Equal(2, shop["branchCount"]!.GetValue<int>());
        var branches = shop["branches"]!.AsArray();
        Assert.Equal("main", branches[0]!["name"]!.GetValue<string>());
        Assert.Equal(1, branches[1]!["total"]!.GetValue<long>());
    }

    [Fact]
    public async Task List_branches_with_pull_requests()
    {
        using var h = new Harness();
        var (summary, body) = await h.Ok("sonar_list_branches", new { projects = new[] { "SHOP" }, includePullRequests = true });
        Assert.Equal("1 project, 2 branches", summary);
        var shop = body["projects"]![0]!;
        Assert.Equal("main", shop["main"]!.GetValue<string>());
        Assert.Equal("feature/checkout", shop["pullRequests"]![0]!["branch"]!.GetValue<string>());
        Assert.Equal("ERROR", shop["branches"]![1]!["qualityGate"]!.GetValue<string>());
    }
}
