using SonarMcp.Core.Audit;
using SonarMcp.Core.Sonar;

namespace SonarMcp.Tests;

public sealed class ExecutorTests
{
    [Fact]
    public async Task No_instance_configured_says_what_to_do()
    {
        using var dir = new TempDir();
        var store = new Core.Instances.InstanceStore(dir.AppPaths, new FakeProtector());
        var executor = new Core.Tools.ToolExecutor(store, new FakeSessionFactory(FakeSonar.Sample(), new(), new(dir.AppPaths, TimeSpan.FromHours(1))), new AuditLog(dir.AppPaths));
        var r = await executor.ExecuteAsync("sonar_overview", null, "Claude Code", TestContext.Current.CancellationToken);
        Assert.True(r.IsError);
        Assert.Contains("add one in SonarQube MCP Manager", r.Text);
    }

    [Fact]
    public async Task Unknown_instance_lists_configured_ones()
    {
        using var h = new Harness();
        Assert.Equal("Unknown instance “TEST”. Configured: PROD.", await h.Error("sonar_overview", new { instance = "TEST" }));
    }

    [Fact]
    public async Task Missing_token_names_the_instance()
    {
        using var h = new Harness(withToken: false);
        var text = await h.Error("sonar_overview");
        Assert.Contains("Token for instance PROD missing", text);
        Assert.Equal("token missing", h.Records().Single().Result);
    }

    [Fact]
    public async Task Rejected_token_is_marked_and_never_echoed()
    {
        var sonar = new ThrowingSonar(new SonarApiException(SonarErrorKind.Unauthorized, $"Token {Fake.Token} rejected (401)", 401));
        using var h = new Harness(client: sonar);
        var text = await h.Error("sonar_overview");
        Assert.DoesNotContain(Fake.Token, text);
        Assert.NotNull(h.Store.Find("PROD")!.LastAuthFailure);
        Assert.Equal("401 token invalid", h.Records().Single().Result);
    }

    [Fact]
    public async Task Audit_record_has_metadata_only()
    {
        using var h = new Harness();
        await h.Ok("sonar_analyze_rule", new { ruleKey = "java:S2077", projects = new[] { "SHOP" } });
        var r = h.Records().Single();
        Assert.Equal("Claude Code", r.Client);
        Assert.Equal("PROD", r.Instance);
        Assert.Equal("SHOP", r.Project);
        Assert.Equal(3, r.Findings);
        Assert.Equal(AuditOutcome.Ok, r.Outcome);
        var raw = string.Join("\n", Directory.GetFiles(h.Paths.LogsDirectory).Select(File.ReadAllText));
        Assert.DoesNotContain("code src/Db.java", raw);
        Assert.DoesNotContain(Fake.Token, raw);
    }

    [Fact]
    public async Task System_tools_work_without_sonarqube()
    {
        using var h = new Harness();
        var (summary, body) = await h.Ok("sonar_list_instances");
        Assert.Equal("1 instance: PROD", summary);
        Assert.Equal("mqr", body["instances"]![0]!["severityModel"]!.GetValue<string>());
        Assert.Equal("ok", body["instances"]![0]!["token"]!.GetValue<string>());
        var (pong, _) = await h.Ok("ping");
        Assert.Equal("pong", pong);
        Assert.Empty(h.Sonar.Queries);
    }

    [Fact]
    public void Tool_list_names_instances_and_their_severities()
    {
        using var h = new Harness();
        var overview = h.Executor.VisibleTools().Single(t => t.Name == "sonar_findings_by_rule");
        var props = overview.InputSchema["properties"]!;
        Assert.Equal("PROD", props["instance"]!["enum"]![0]!.GetValue<string>());
        Assert.Equal(["BLOCKER", "HIGH", "MEDIUM", "LOW", "INFO"], props["severity"]!["items"]!["enum"]!.AsArray().Select(v => v!.GetValue<string>()));
        Assert.Contains("PROD (default)", h.Executor.Instructions());
        Assert.Equal(7, h.Executor.VisibleTools().Count);
    }

    private sealed class ThrowingSonar(Exception ex) : ISonarClient
    {
        public ServerCapabilities Capabilities => ServerCapabilities.From("10.8.0.1", "community");

        public Task<IReadOnlyList<SonarProject>> SearchProjectsAsync(CancellationToken ct) => throw ex;

        public Task<IssuePage> SearchIssuesAsync(IssueQuery query, CancellationToken ct) => throw ex;

        public Task<RuleInfo> GetRuleAsync(string ruleKey, CancellationToken ct) => throw ex;

        public Task<IReadOnlyList<SourceLine>> GetSourceLinesAsync(string component, int from, int to, string? branch, string? pullRequest, CancellationToken ct) => throw ex;

        public Task<IReadOnlyList<BranchInfo>> ListBranchesAsync(string project, CancellationToken ct) => throw ex;

        public Task<IReadOnlyList<PullRequestInfo>> ListPullRequestsAsync(string project, CancellationToken ct) => throw ex;

        public Task<IReadOnlyList<ChangelogEntry>> GetChangelogAsync(string issueKey, CancellationToken ct) => throw ex;
    }
}
