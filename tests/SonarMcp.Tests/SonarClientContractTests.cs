using System.Net;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Sonar;

namespace SonarMcp.Tests;

/// <summary>Stage 2: the client reads Web API response examples correctly and sends the right parameters.</summary>
public sealed class SonarClientContractTests
{
    private static readonly Instance Prod = new() { Name = "PROD", Url = Fake.Url };

    private static (SonarClient Client, FakeHttp Http) Create(string version = "10.8.0.1", Action<FakeHttp>? routes = null, List<TimeSpan>? delays = null)
    {
        var http = new FakeHttp();
        routes?.Invoke(http);
        var sonarHttp = new SonarHttp(Prod, Fake.Token, new ServerSettings(), http, (d, _) =>
        {
            delays?.Add(d);
            return Task.CompletedTask;
        });
        return (new SonarClient(sonarHttp, ServerCapabilities.From(version, "enterprise")), http);
    }

    [Fact]
    public async Task Mqr_issue_search_maps_parameters_and_parses_impacts()
    {
        var (client, http) = Create(routes: h => h.OnFixture("api/issues/search", "issues_search_mqr.json"));
        var page = await client.SearchIssuesAsync(new IssueQuery
        {
            Projects = ["com.example:project"],
            Categories = [Category.Security],
            Severities = ["BLOCKER"],
            Facets = [FacetKind.Severity, FacetKind.Category, FacetKind.Rule],
            PageSize = 100,
            WithComments = true,
        }, TestContext.Current.CancellationToken);

        var url = Uri.UnescapeDataString(http.Requests.Single().Url);
        Assert.Contains("projects=com.example:project", url);
        Assert.Contains("impactSoftwareQualities=SECURITY", url);
        Assert.Contains("impactSeverities=BLOCKER", url);
        Assert.Contains("issueStatuses=OPEN,CONFIRMED", url);
        Assert.Contains("facets=impactSeverities,impactSoftwareQualities,rules", url);
        Assert.Contains("additionalFields=comments", url);
        Assert.DoesNotContain("types=", url);

        Assert.Equal(2, page.Total);
        var i = page.Issues[0];
        Assert.Equal("BLOCKER", i.Severity);
        Assert.Equal([new IssueImpact(Category.Security, "BLOCKER"), new IssueImpact(Category.Maintainability, "LOW")], i.Impacts);
        Assert.Equal("src/main/java/com/example/Db.java", i.Path);
        Assert.Equal(81, i.Line);
        Assert.Equal(83, i.EndLine);
        Assert.Equal(new DateTimeOffset(2013, 5, 13, 15, 55, 39, TimeSpan.Zero), i.CreationDate);
        Assert.Equal("Checked & **real**", i.Comments.Single().Text);
        Assert.Equal(["confirm", "accept", "falsepositive"], i.Transitions);
        Assert.Equal("develop", page.Issues[1].Branch);
        Assert.Null(page.Issues[1].Line);

        Assert.Equal([new FacetValue("BLOCKER", 1), new FacetValue("LOW", 2)], page.Facet(FacetKind.Severity));
        Assert.Equal(["Security", "Maintainability"], page.Facet(FacetKind.Category).Select(v => v.Value));
    }

    [Fact]
    public async Task Legacy_issue_search_uses_types_severities_and_resolved()
    {
        var (client, http) = Create("9.9.4.87374", h => h.OnFixture("api/issues/search", "issues_search_legacy.json"));
        var page = await client.SearchIssuesAsync(new IssueQuery
        {
            Categories = [Category.Reliability, Category.Maintainability],
            Severities = ["major"],
            Facets = [FacetKind.Severity, FacetKind.Category],
        }, TestContext.Current.CancellationToken);

        var url = Uri.UnescapeDataString(http.Requests.Single().Url);
        Assert.Contains("types=BUG,CODE_SMELL", url);
        Assert.Contains("severities=MAJOR", url);
        Assert.Contains("resolved=false", url);
        Assert.Contains("facets=severities,types", url);
        Assert.DoesNotContain("impact", url);

        var i = page.Issues.Single();
        Assert.Equal("MAJOR", i.Severity);
        Assert.Equal([new IssueImpact(Category.Reliability, "MAJOR")], i.Impacts);
        Assert.Equal(["Reliability"], page.Facet(FacetKind.Category).Select(v => v.Value));
    }

    [Fact]
    public async Task Rule_description_sections_become_plain_text()
    {
        var (client, _) = Create(routes: h => h.OnFixture("api/rules/show", "rules_show.json"));
        var rule = await client.GetRuleAsync("java:S2077", TestContext.Current.CancellationToken);
        Assert.Equal("Formatting SQL queries is security-sensitive", rule.Name);
        Assert.Equal("Java", rule.Language);
        Assert.Equal("HIGH", rule.Severity);
        Assert.Contains("## Why is this an issue?", rule.Description);
        Assert.Contains("Formatted SQL queries can be difficult to maintain.", rule.Description);
        Assert.Contains("- first", rule.Description);
        Assert.Contains("```\nString q = \"SELECT * FROM t WHERE id = \" + id;\n  run(q);\n```", rule.Description);
        Assert.DoesNotContain("<", rule.Description.Replace("<todo>", ""));
    }

    [Fact]
    public async Task Source_lines_lose_their_markup()
    {
        var (client, http) = Create(routes: h => h.OnFixture("api/sources/lines", "sources_lines.json"));
        var lines = await client.GetSourceLinesAsync("p:src/A.java", 80, 81, "develop", null, TestContext.Current.CancellationToken);
        Assert.Equal("public void run() {", lines[0].Code);
        Assert.Equal("  q = \"SELECT \" + id; // <todo>", lines[1].Code);
        Assert.Contains("branch=develop", http.Requests.Single().Url);
    }

    [Fact]
    public async Task Branches_pull_requests_changelog_and_projects()
    {
        var (client, _) = Create(routes: h => h
            .OnFixture("api/project_branches/list", "project_branches_list.json")
            .OnFixture("api/project_pull_requests/list", "project_pull_requests_list.json")
            .OnFixture("api/issues/changelog", "issues_changelog.json")
            .OnFixture("api/components/search_projects", "components_search_projects.json"));
        var ct = TestContext.Current.CancellationToken;

        var branches = await client.ListBranchesAsync("p", ct);
        Assert.True(branches[0].IsMain);
        Assert.Equal("ERROR", branches[1].QualityGate);
        Assert.False(branches[1].ExcludedFromPurge);

        var pr = (await client.ListPullRequestsAsync("p", ct)).Single();
        Assert.Equal(("123", "feature/bar", "feature/foo"), (pr.Key, pr.Branch, pr.Base));

        var log = (await client.GetChangelogAsync("k", ct)).Single();
        Assert.Equal("Max Muster", log.User);
        Assert.Equal(new ChangelogDiff("issueStatus", "OPEN", "ACCEPTED"), log.Diffs.Single());

        var projects = await client.SearchProjectsAsync(ct);
        Assert.Equal(2, projects.Count);
        Assert.NotNull(projects[0].LastAnalysis);
        Assert.Null(projects[1].LastAnalysis);
    }

    [Fact]
    public async Task Detection_reads_version_and_edition()
    {
        var http = new FakeHttp().On("api/server/version", "2025.1.0.102418").On("api/navigation/global", "{\"edition\":\"enterprise\"}");
        var (version, edition) = await SonarClient.DetectAsync(new SonarHttp(Prod, Fake.Token, new ServerSettings(), http), TestContext.Current.CancellationToken);
        Assert.Equal(("2025.1.0.102418", "enterprise"), (version, edition));
    }

    [Fact]
    public async Task Detection_rejects_a_non_sonarqube_url()
    {
        var http = new FakeHttp().On("api/server/version", "<html>login</html>");
        var ex = await Assert.ThrowsAsync<SonarApiException>(() => SonarClient.DetectAsync(new SonarHttp(Prod, Fake.Token, new ServerSettings(), http), TestContext.Current.CancellationToken));
        Assert.Contains("check the URL", ex.Message);
    }

    [Fact]
    public async Task Token_is_sent_as_basic_auth_and_never_in_messages()
    {
        var (client, http) = Create(routes: h => h.On("api/rules/show", "{\"errors\":[{\"msg\":\"Unauthorized\"}]}", HttpStatusCode.Unauthorized));
        var ex = await Assert.ThrowsAsync<SonarApiException>(() => client.GetRuleAsync("x", TestContext.Current.CancellationToken));
        Assert.Equal(SonarErrorKind.Unauthorized, ex.Kind);
        Assert.Contains("PROD", ex.Message);
        Assert.DoesNotContain(Fake.Token, ex.Message);
        Assert.StartsWith("Basic ", http.Requests.Single().Authorization);
    }

    [Fact]
    public async Task One_retry_on_503_with_retry_after()
    {
        var delays = new List<TimeSpan>();
        var (client, http) = Create(delays: delays, routes: h => h
            .On("api/rules/show", "", HttpStatusCode.ServiceUnavailable, TimeSpan.FromSeconds(3))
            .OnFixture("api/rules/show", "rules_show.json"));
        var rule = await client.GetRuleAsync("java:S2077", TestContext.Current.CancellationToken);
        Assert.Equal("java:S2077", rule.Key);
        Assert.Equal(2, http.Requests.Count);
        Assert.Equal([TimeSpan.FromSeconds(3)], delays);
    }

    [Fact]
    public async Task Second_429_fails_with_a_clear_message()
    {
        var (client, http) = Create(routes: h => h.On("api/rules/show", "", (HttpStatusCode)429));
        var ex = await Assert.ThrowsAsync<SonarApiException>(() => client.GetRuleAsync("x", TestContext.Current.CancellationToken));
        Assert.Equal(SonarErrorKind.RateLimited, ex.Kind);
        Assert.Equal(2, http.Requests.Count);
    }

    [Fact]
    public async Task Error_text_from_sonarqube_is_passed_on()
    {
        var (client, _) = Create(routes: h => h.On("api/issues/search", "{\"errors\":[{\"msg\":\"Can return only the first 10000 results.\"}]}", HttpStatusCode.BadRequest));
        var ex = await Assert.ThrowsAsync<SonarApiException>(() => client.SearchIssuesAsync(new IssueQuery { Page = 21, PageSize = 500 }, TestContext.Current.CancellationToken));
        Assert.Contains("Can return only the first 10000 results.", ex.Message);
    }
}
