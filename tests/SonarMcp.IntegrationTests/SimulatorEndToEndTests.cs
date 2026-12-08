using System.Text.Json.Nodes;
using SonarSimulator;

namespace SonarMcp.IntegrationTests;

/// <summary>
/// All MCP tools end to end: the real sonar-mcp process over stdio, as Claude Code calls it, against
/// the SonarQube simulator in the variants the server has to handle.
/// </summary>
public sealed class SimulatorEndToEndTests
{
    private static async Task<(Simulator Sim, McpProcess Mcp)> StartAsync(SimulatorOptions? options = null, string token = SimulatorOptions.BrowseToken, JsonObject? settings = null)
    {
        var sim = await Simulator.StartAsync(options, ct: TestContext.Current.CancellationToken);
        var mcp = new McpProcess();
        if (settings is not null)
        {
            mcp.WriteSettings(settings);
        }

        await mcp.AddInstanceAsync("SIM", sim.BaseUrl, token, isDefault: true);
        await mcp.StartAsync();
        return (sim, mcp);
    }

    private static JsonObject Args(params (string Name, JsonNode? Value)[] values)
    {
        var o = new JsonObject();
        foreach (var (n, v) in values)
        {
            o[n] = v;
        }

        return o;
    }

    private static JsonArray Arr(params string[] values) => new(values.Select(v => (JsonNode)v).ToArray());

    [Fact]
    public async Task Cli_test_detects_version_and_edition()
    {
        await using var sim = await Simulator.StartAsync(new SimulatorOptions { Version = "10.4.1.88267", Edition = "developer" }, ct: TestContext.Current.CancellationToken);
        await using var mcp = new McpProcess();
        await mcp.AddInstanceAsync("SIM", sim.BaseUrl, SimulatorOptions.BrowseToken);

        var (exit, output, error) = await mcp.RunCliAsync(["instance", "test", "SIM"]);
        Assert.True(exit == 0, error);
        Assert.Contains("SonarQube 10.4", output);
        Assert.Contains("developer", output);
        Assert.Contains("Projects the token can browse: 3", output);

        (exit, output, _) = await mcp.RunCliAsync(["instance", "list"]);
        Assert.Equal(0, exit);
        Assert.Contains("SIM (default)", output);
        Assert.DoesNotContain(SimulatorOptions.BrowseToken, output);
    }

    [Fact]
    public async Task All_tools_on_current_enterprise_server()
    {
        var (sim, mcp) = await StartAsync();
        await using var _ = sim;
        await using var __ = mcp;

        Assert.Equal(
            ["sonar_list_instances", "ping", "sonar_overview", "sonar_list_branches", "sonar_findings_by_rule", "sonar_analyze_rule", "sonar_get_finding"],
            await mcp.ListToolsAsync());

        var ping = await mcp.CallAsync("ping");
        Assert.False(ping.IsError, ping.Text);

        var instances = await mcp.CallAsync("sonar_list_instances");
        Assert.False(instances.IsError, instances.Text);
        Assert.Contains("SIM", instances.Text);
        Assert.DoesNotContain(SimulatorOptions.BrowseToken, instances.Text);

        sim.ClearRequests();
        var overview = await mcp.CallAsync("sonar_overview");
        Assert.False(overview.IsError, overview.Text);
        Assert.Contains("3 projects", overview.Summary);
        Assert.Contains("9 open findings", overview.Summary);
        Assert.Contains("BLOCKER", overview.Text);
        // Counts only through facets: no finding bodies are loaded for the matrix.
        Assert.All(sim.Requests.Where(r => r.Path == "/api/issues/search"), r => Assert.Contains("ps=1", r.Query));

        var branches = await mcp.CallAsync("sonar_list_branches", Args(("projects", Arr("SHOP")), ("includePullRequests", true)));
        Assert.False(branches.IsError, branches.Text);
        Assert.Contains("develop", branches.Text);
        Assert.Contains("17", branches.Text);

        var develop = await mcp.CallAsync("sonar_overview", Args(("projects", Arr("SHOP")), ("branch", "develop")));
        Assert.False(develop.IsError, develop.Text);
        Assert.Contains("8 open findings", develop.Summary);

        var unknownBranch = await mcp.CallAsync("sonar_overview", Args(("projects", Arr("SHOP")), ("branch", "nope")));
        Assert.True(unknownBranch.IsError);
        Assert.Contains("main, develop", unknownBranch.Text);

        var byRule = await mcp.CallAsync("sonar_findings_by_rule");
        Assert.False(byRule.IsError, byRule.Text);
        Assert.Equal("8 open findings in 4 rules, 4 files", byRule.Summary);
        Assert.Contains("java:S2077", byRule.Text);

        var analyze = await mcp.CallAsync("sonar_analyze_rule", Args(("ruleKey", "java:S2077")));
        Assert.False(analyze.IsError, analyze.Text);
        Assert.Contains("4 open findings of rule java:S2077", analyze.Summary);
        Assert.Contains("SELECT * FROM orders WHERE id = ", analyze.Text);
        Assert.Contains("Use parameterized queries", analyze.Text);
        Assert.DoesNotContain("&quot;", analyze.Text);
        Assert.DoesNotContain("<span", analyze.Text);

        var pr = await mcp.CallAsync("sonar_analyze_rule", Args(("ruleKey", "java:S2077"), ("projects", Arr("SHOP")), ("pullRequest", "17")));
        Assert.False(pr.IsError, pr.Text);
        Assert.Contains("1 open finding of rule java:S2077", pr.Summary);
        Assert.Contains("UPDATE orders", pr.Text);

        var finding = await mcp.CallAsync("sonar_get_finding", Args(("findingKey", "AX1")));
        Assert.False(finding.IsError, finding.Text);
        Assert.Contains("trusted", finding.Text);
        Assert.Contains("Max Muster", finding.Text);
        Assert.Contains("SELECT * FROM orders", finding.Text);

        var missing = await mcp.CallAsync("sonar_get_finding", Args(("findingKey", "NOPE")));
        Assert.True(missing.IsError);

        // Audit log: metadata only, never the token.
        var logs = Directory.GetFiles(Path.Combine(mcp.DataRoot, "logs"), "*", SearchOption.AllDirectories);
        Assert.NotEmpty(logs);
        var audit = string.Concat(logs.Select(File.ReadAllText));
        Assert.Contains("sonar_analyze_rule", audit);
        Assert.DoesNotContain(SimulatorOptions.BrowseToken, audit);
        Assert.DoesNotContain("SELECT * FROM", audit);
        Assert.DoesNotContain(SimulatorOptions.BrowseToken, mcp.Stderr);
    }

    [Fact]
    public async Task Legacy_community_server_uses_old_parameters()
    {
        // Strict simulator: impact or issueStatuses parameters would be rejected with 400.
        var (sim, mcp) = await StartAsync(new SimulatorOptions { Version = "9.9.8.100196", Edition = "community" });
        await using var _ = sim;
        await using var __ = mcp;

        var overview = await mcp.CallAsync("sonar_overview");
        Assert.False(overview.IsError, overview.Text);
        Assert.Contains("8 open findings", overview.Summary); // legacy: one type per finding
        Assert.Contains("CRITICAL", overview.Text);
        Assert.DoesNotContain("both rows", overview.Text);
        Assert.Contains(sim.Requests, r => r.Path == "/api/issues/search" && r.Query.Contains("resolved=false"));
        Assert.DoesNotContain(sim.Requests, r => r.Query.Contains("impact") || r.Query.Contains("issueStatuses"));

        var bySeverity = await mcp.CallAsync("sonar_findings_by_rule", Args(("severity", Arr("BLOCKER"))));
        Assert.False(bySeverity.IsError, bySeverity.Text);
        Assert.Contains("3 open findings", bySeverity.Summary);

        var analyze = await mcp.CallAsync("sonar_analyze_rule", Args(("ruleKey", "java:S2077")));
        Assert.False(analyze.IsError, analyze.Text);
        Assert.Contains("Use parameterized queries", analyze.Text);

        // Community Build: only the main branch.
        var branch = await mcp.CallAsync("sonar_overview", Args(("projects", Arr("SHOP")), ("branch", "develop")));
        Assert.True(branch.IsError);
        Assert.Contains("main", branch.Text);
    }

    [Fact]
    public async Task Server_10_4_has_three_impact_severities()
    {
        var (sim, mcp) = await StartAsync(new SimulatorOptions { Version = "10.4.1.88267", Edition = "developer" });
        await using var _ = sim;
        await using var __ = mcp;

        var overview = await mcp.CallAsync("sonar_overview");
        Assert.False(overview.IsError, overview.Text);
        Assert.Contains("9 open findings", overview.Summary);
        Assert.Contains(sim.Requests, r => r.Query.Contains("issueStatuses=OPEN%2CCONFIRMED") || r.Query.Contains("issueStatuses=OPEN,CONFIRMED"));
        Assert.DoesNotContain("BLOCKER", overview.Text);

        var high = await mcp.CallAsync("sonar_findings_by_rule", Args(("severity", Arr("HIGH"))));
        Assert.False(high.IsError, high.Text);
        Assert.Contains("5 open findings", high.Summary);
    }

    [Fact]
    public async Task Server_2025_is_treated_as_newest()
    {
        var (sim, mcp) = await StartAsync(new SimulatorOptions { Version = "2025.1.0.102418", Edition = "enterprise" });
        await using var _ = sim;
        await using var __ = mcp;

        var result = await mcp.CallAsync("sonar_findings_by_rule", Args(("severity", Arr("BLOCKER"))));
        Assert.False(result.IsError, result.Text);
        Assert.Contains("3 open findings", result.Summary);
    }

    [Fact]
    public async Task Expired_token_is_reported_without_leaking_it()
    {
        var (sim, mcp) = await StartAsync(token: SimulatorOptions.ExpiredToken);
        await using var _ = sim;
        await using var __ = mcp;

        var result = await mcp.CallAsync("sonar_overview");
        Assert.True(result.IsError);
        Assert.Contains("401", result.Text);
        Assert.DoesNotContain(SimulatorOptions.ExpiredToken, result.Text);
        Assert.DoesNotContain(SimulatorOptions.ExpiredToken, mcp.Stderr);

        var instances = await mcp.CallAsync("sonar_list_instances");
        Assert.DoesNotContain(SimulatorOptions.ExpiredToken, instances.Text);
    }

    [Fact]
    public async Task Projects_without_access_are_not_visible()
    {
        var (sim, mcp) = await StartAsync(token: SimulatorOptions.NoAccessToken);
        await using var _ = sim;
        await using var __ = mcp;

        var overview = await mcp.CallAsync("sonar_overview");
        Assert.False(overview.IsError, overview.Text);
        Assert.Contains("2 projects", overview.Summary);
        Assert.DoesNotContain("OPS", overview.Text);

        var ops = await mcp.CallAsync("sonar_overview", Args(("projects", Arr("OPS"))));
        Assert.True(ops.IsError, ops.Text);
    }

    [Fact]
    public async Task Rate_limit_is_retried_once()
    {
        var (sim, mcp) = await StartAsync();
        await using var _ = sim;
        await using var __ = mcp;

        sim.Faults.Enqueue(new Fault(FaultKind.TooManyRequests, "/api/rules/show", RetryAfterSeconds: 1));
        var result = await mcp.CallAsync("sonar_analyze_rule", Args(("ruleKey", "java:S1192")));
        Assert.False(result.IsError, result.Text);
        Assert.Equal(2, sim.Requests.Count(r => r.Path == "/api/rules/show"));
    }

    [Fact]
    public async Task Persistent_unavailability_is_reported()
    {
        var (sim, mcp) = await StartAsync();
        await using var _ = sim;
        await using var __ = mcp;

        sim.Faults.Enqueue(new Fault(FaultKind.Unavailable, "/api/issues/search", Count: 50, RetryAfterSeconds: 0));
        var result = await mcp.CallAsync("sonar_overview");
        Assert.True(result.IsError);
        Assert.Contains("503", result.Text);
    }

    [Fact]
    public async Task Slow_answer_runs_into_the_timeout()
    {
        var (sim, mcp) = await StartAsync(settings: new JsonObject { ["timeoutSeconds"] = 2 });
        await using var _ = sim;
        await using var __ = mcp;

        sim.Faults.Enqueue(new Fault(FaultKind.Slow, "/api/issues/search", Count: 50, DelayMilliseconds: 5000));
        var result = await mcp.CallAsync("sonar_get_finding", Args(("findingKey", "AX1")));
        Assert.True(result.IsError);
        Assert.Contains("did not answer within 2 s", result.Text);
    }

    [Fact]
    public async Task Aborted_connection_is_reported()
    {
        var (sim, mcp) = await StartAsync();
        await using var _ = sim;
        await using var __ = mcp;

        sim.Faults.Enqueue(new Fault(FaultKind.Abort, "/api/project_branches/list", Count: 5));
        var result = await mcp.CallAsync("sonar_list_branches", Args(("projects", Arr("SHOP"))));
        Assert.True(result.IsError);
        Assert.Contains("SIM", result.Text);
    }

    [Fact]
    public async Task Search_limit_of_10000_is_stated()
    {
        var (sim, mcp) = await StartAsync(new SimulatorOptions { BulkIssues = 10_250 });
        await using var _ = sim;
        await using var __ = mcp;

        var byRule = await mcp.CallAsync("sonar_findings_by_rule", Args(("projects", Arr("BULK"))));
        Assert.False(byRule.IsError, byRule.Text);
        Assert.Contains("10,000", byRule.Text);

        var analyze = await mcp.CallAsync("sonar_analyze_rule", Args(("ruleKey", "py:S1481"), ("projects", Arr("BULK"))));
        Assert.False(analyze.IsError, analyze.Text);
        Assert.Contains("10,000", analyze.Text);
        Assert.Contains("250 more exist", analyze.Text);
        Assert.DoesNotContain(sim.Requests, r => r.Status == 400);
    }
}
