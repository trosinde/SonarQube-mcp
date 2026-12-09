using SonarMcp.Core.Instances;

namespace SonarMcp.Tests;

public sealed class FindingToolTests
{
    [Fact]
    public async Task Rules_sorted_by_severity_then_count_with_projects_and_files()
    {
        using var h = new Harness();
        var (summary, body) = await h.Ok("sonar_findings_by_rule");

        Assert.Equal("7 open findings in 3 rules, 4 files", summary);
        var rules = body["rules"]!.AsArray();
        Assert.Equal(["java:S2077", "java:S2259", "java:S1192"], rules.Select(r => r!["key"]!.GetValue<string>()));
        var sql = rules[0]!;
        Assert.Equal("Formatting SQL queries is security-sensitive", sql["name"]!.GetValue<string>());
        Assert.Equal("BLOCKER", sql["severity"]!.GetValue<string>());
        Assert.Equal(4, sql["count"]!.GetValue<long>());
        Assert.Equal(3, sql["files"]!.GetValue<long>());
        Assert.Equal(3, sql["projects"]!["SHOP"]!.GetValue<long>());
        Assert.Equal(1, sql["projects"]!["OPS"]!.GetValue<long>());
        Assert.Equal(1, sql["severities"]!["HIGH"]!.GetValue<long>());

        // numbers only: every search is facet-only
        Assert.All(h.Sonar.Queries, q => Assert.Equal(1, q.PageSize));
    }

    [Fact]
    public async Task File_counts_are_left_out_beyond_one_request_of_projects()
    {
        using var h = new Harness();
        for (var i = 0; i < 60; i++)
        {
            h.Sonar.Projects.Add(new Core.Sonar.SonarProject($"P{i:D2}", $"Project {i}", null));
        }

        var (summary, body) = await h.Ok("sonar_findings_by_rule");
        Assert.Equal("7 open findings in 3 rules", summary);
        Assert.Null(body["rules"]![0]!["files"]);
        Assert.Contains(body["notes"]!.AsArray(), n => n!.GetValue<string>().Contains("pass “projects”"));
        Assert.All(h.Sonar.Queries, q => Assert.Empty(q.Projects));
    }

    [Fact]
    public async Task Category_and_severity_filter()
    {
        using var h = new Harness();
        var (summary, body) = await h.Ok("sonar_findings_by_rule", new { category = new[] { "Vulnerability" }, severity = new[] { "blocker" } });
        Assert.StartsWith("3 open findings in 1 rule", summary);
        Assert.Equal("Security", body["filter"]!["category"]![0]!.GetValue<string>());
        Assert.Equal("BLOCKER", body["filter"]!["severity"]![0]!.GetValue<string>());
    }

    [Fact]
    public async Task Unknown_severity_lists_the_values_of_the_instance()
    {
        using var h = new Harness();
        var text = await h.Error("sonar_findings_by_rule", new { severity = new[] { "CRITICAL" } });
        Assert.Contains("BLOCKER, HIGH, MEDIUM, LOW, INFO", text);
        Assert.Contains("model mqr", text);
    }

    [Fact]
    public async Task Legacy_server_uses_its_own_severities()
    {
        var legacy = FakeSonar.Sample("9.9.4.87374", "community");
        legacy.Add("L1", "SHOP", "src/A.java", 3, "java:S2077", (Core.Sonar.Category.Security, "CRITICAL"));
        using var h = new Harness(legacy);
        var (_, body) = await h.Ok("sonar_findings_by_rule", new { severity = new[] { "critical" } });
        Assert.Equal("legacy", body["severityModel"]!.GetValue<string>());
        Assert.Equal(1, body["totalFindings"]!.GetValue<long>());
    }

    [Fact]
    public async Task Limit_reports_omitted_rules()
    {
        using var h = new Harness();
        var (summary, body) = await h.Ok("sonar_findings_by_rule", new { limit = 1 });
        Assert.Contains("(top 1 shown)", summary);
        Assert.Equal(2, body["omittedRules"]!.GetValue<int>());
    }

    [Fact]
    public async Task Analyze_rule_groups_by_file_and_fetches_code_once_per_file()
    {
        using var h = new Harness();
        var (summary, body) = await h.Ok("sonar_analyze_rule", new { ruleKey = "java:S2077", contextLines = 2 });

        Assert.Equal("4 open findings of rule java:S2077 (Formatting SQL queries is security-sensitive) in 3 files; page 1/1 with 4", summary);
        Assert.Equal("Formatted SQL queries can be difficult to maintain and debug.", body["rule"]!["description"]!.GetValue<string>());
        var files = body["files"]!.AsArray();
        Assert.Equal(["src/Main.java", "src/Db.java", "src/Repo.java"], files.Select(f => f!["path"]!.GetValue<string>()));
        var db = files[1]!;
        Assert.Equal(2, db["findings"]!.AsArray().Count);
        var code = db["code"]!.GetValue<string>();
        Assert.Contains(">10 | code src/Db.java line 10", code);
        Assert.Contains(">40 | code src/Db.java line 40", code);
        Assert.Contains("...", code);
        Assert.Single(h.Sonar.SourceRequests, r => r.Component == "SHOP:src/Db.java");
        Assert.Equal(3, h.Sonar.SourceRequests.Count);
        Assert.Equal(4, h.Records()[^1].Findings);
    }

    [Fact]
    public async Task Analyze_rule_pages_by_size_budget()
    {
        var sonar = FakeSonar.Sample();
        for (var i = 0; i < 40; i++)
        {
            sonar.Add($"P{i}", "OPS", $"src/F{i}.java", 30, "java:S2077", (Core.Sonar.Category.Security, "HIGH"));
        }

        using var h = new Harness(sonar, new ServerSettings { PageBudgetChars = 12_000 });
        var (s1, p1) = await h.Ok("sonar_analyze_rule", new { ruleKey = "java:S2077" });
        var pages = p1["pages"]!.GetValue<int>();
        Assert.True(pages > 1);
        Assert.Equal(44, p1["totalFindings"]!.GetValue<int>());
        Assert.Contains("on the next pages", s1);
        Assert.NotNull(p1["rule"]!["description"]);

        var seen = p1["findingsOnPage"]!.GetValue<int>();
        for (var page = 2; page <= pages; page++)
        {
            var (_, p) = await h.Ok("sonar_analyze_rule", new { ruleKey = "java:S2077", page });
            Assert.Null(p["rule"]!["description"]);
            seen += p["findingsOnPage"]!.GetValue<int>();
            Assert.Equal(44 - seen, p["remaining"]?.GetValue<int>() ?? 0);
        }

        Assert.Equal(44, seen);
        var error = await h.Error("sonar_analyze_rule", new { ruleKey = "java:S2077", page = pages + 1 });
        Assert.Equal($"Page {pages + 1} does not exist – there are {pages} page(s).", error);
    }

    [Fact]
    public async Task Analyze_rule_with_branch_needs_one_project()
    {
        using var h = new Harness();
        var text = await h.Error("sonar_analyze_rule", new { ruleKey = "java:S2077", branch = "develop" });
        Assert.Contains("exactly one project", text);
        var (_, body) = await h.Ok("sonar_analyze_rule", new { ruleKey = "java:S2077", branch = "develop", projects = new[] { "SHOP" } });
        Assert.Equal("AX7", body["files"]![0]!["findings"]![0]!["key"]!.GetValue<string>());
    }

    [Fact]
    public async Task Unknown_branch_or_pull_request_is_reported_not_returned_as_zero_findings()
    {
        using var h = new Harness();
        var branch = await h.Error("sonar_analyze_rule", new { ruleKey = "java:S2077", branch = "nope", projects = new[] { "SHOP" } });
        Assert.Equal("Branch “nope” not found in SHOP. Branches: main, develop.", branch);
        var byRule = await h.Error("sonar_findings_by_rule", new { branch = "nope", projects = new[] { "SHOP" } });
        Assert.Equal("Branch “nope” not found in SHOP. Branches: main, develop.", byRule);
        var pr = await h.Error("sonar_findings_by_rule", new { pullRequest = "99", projects = new[] { "SHOP" } });
        Assert.StartsWith("Pull request “99” not found in SHOP", pr);
        await h.Ok("sonar_findings_by_rule", new { pullRequest = "17", projects = new[] { "SHOP" } });
    }

    [Fact]
    public async Task Get_finding_returns_details_code_comments_and_history()
    {
        using var h = new Harness();
        var (summary, body) = await h.Ok("sonar_get_finding", new { findingKey = "AX1", contextLines = 50 });
        Assert.Equal("BLOCKER finding AX1 in SHOP/src/Db.java:10 – rule java:S2077, status OPEN", summary);
        Assert.Equal("Looks real.", body["comments"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("status: OPEN → CONFIRMED", body["changelog"]![0]!["changes"]![0]!.GetValue<string>());
        Assert.Contains("accept", body["transitions"]!.AsArray().Select(t => t!.GetValue<string>()));
        Assert.Contains(">10 | code src/Db.java line 10", body["code"]!.GetValue<string>());
        Assert.Equal((1, 60), (h.Sonar.SourceRequests[0].From, h.Sonar.SourceRequests[0].To));
    }

    [Fact]
    public async Task Get_finding_of_hidden_project_is_refused()
    {
        using var h = new Harness(configure: i => i.HiddenProjects.Add("SHOP"));
        var text = await h.Error("sonar_get_finding", new { findingKey = "AX1" });
        Assert.StartsWith("no access", text);
        Assert.Empty(h.Sonar.SourceRequests);
    }

    [Fact]
    public async Task Rule_texts_come_from_the_shared_file_cache()
    {
        using var h = new Harness();
        await h.Ok("sonar_analyze_rule", new { ruleKey = "java:S2077" });
        var requests = h.Sonar.RuleRequests;
        await h.Ok("sonar_get_finding", new { findingKey = "AX1" });
        Assert.Equal(requests, h.Sonar.RuleRequests);
    }
}
