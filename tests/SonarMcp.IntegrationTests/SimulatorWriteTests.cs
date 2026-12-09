using System.Text.Json.Nodes;
using SonarSimulator;

namespace SonarMcp.IntegrationTests;

/// <summary>
/// The write tools end to end: the real sonar-mcp process over stdio against the simulator's write
/// endpoints – dry run, execute, overwrite protection, limit, rights and the approval without Manager.
/// </summary>
public sealed class SimulatorWriteTests
{
    private const string Rule = "java:S2077";

    private static async Task<(Simulator Sim, McpProcess Mcp)> StartAsync(string token = SimulatorOptions.AdminToken, string? mode = "Allowed",
        bool connectionTest = true, JsonObject? settings = null, params string[] writable)
    {
        var sim = await Simulator.StartAsync(ct: TestContext.Current.CancellationToken);
        var mcp = new McpProcess();
        if (settings is not null)
        {
            mcp.WriteSettings(settings);
        }

        await mcp.AddInstanceAsync("SIM", sim.BaseUrl, token, isDefault: true);
        if (connectionTest)
        {
            var (exit, _, error) = await mcp.RunCliAsync(["instance", "test", "SIM"]);
            Assert.True(exit == 0, error);
        }

        foreach (var project in writable.Length > 0 ? writable : ["SHOP"])
        {
            var (exit, _, error) = await mcp.RunCliAsync(["instance", "write", "SIM", project, "on"]);
            Assert.True(exit == 0, error);
        }

        if (mode is not null)
        {
            File.WriteAllText(Path.Combine(mcp.DataRoot, "permissions.json"),
                new JsonObject { ["groups"] = new JsonObject { ["Comments"] = mode, ["Status"] = mode } }.ToJsonString());
        }

        await mcp.StartAsync();
        sim.ClearRequests();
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

    private static JsonObject AcceptRule() =>
        Args(("ruleKey", Rule), ("projects", Arr("SHOP")), ("action", "accept"), ("comment", "internal endpoint"));

    [Fact]
    public async Task Dry_run_then_execute_with_overwrite_protection()
    {
        var (sim, mcp) = await StartAsync();
        await using var _ = sim;
        await using var __ = mcp;

        Assert.Contains("sonar_set_status", await mcp.ListToolsAsync());

        var preview = await mcp.CallAsync("sonar_set_status", AcceptRule());
        Assert.False(preview.IsError, preview.Text);
        Assert.StartsWith("Preview p-", preview.Summary);
        Assert.Contains("nothing changed. Would accept 3 findings in SHOP.", preview.Summary);
        Assert.Empty(sim.Writes);
        Assert.All(sim.Requests, r => Assert.DoesNotContain(r.Path, new[] { "/api/issues/add_comment", "/api/issues/do_transition", "/api/issues/bulk_change" }));

        sim.Touch("AX2");
        var result = await mcp.CallAsync("sonar_set_status", Args(("previewId", (string)preview.Body!["previewId"]!)));

        Assert.False(result.IsError, result.Text);
        Assert.StartsWith("accept 3 findings in SHOP: 2 done, 1 skipped, 0 failed (job j-", result.Summary);
        Assert.Contains("changed since the dry run", result.Text);
        var write = Assert.Single(sim.Writes);
        Assert.Equal("bulk_change", write.Endpoint);
        Assert.Equal(["AX1", "AX3"], write.Keys);
        Assert.Equal("accept", write.Transition);
        Assert.Equal("[AI-assisted review] internal endpoint", write.Comment);
        Assert.All(sim.Data.Issues.Where(i => i.Key is "AX1" or "AX3"), i => Assert.Equal("ACCEPTED", i.IssueStatus));

        var jobs = Directory.GetFiles(Path.Combine(mcp.DataRoot, "jobs"));
        Assert.DoesNotContain("internal endpoint", File.ReadAllText(Assert.Single(jobs)));
        Assert.DoesNotContain("internal endpoint", string.Concat(Directory.GetFiles(Path.Combine(mcp.DataRoot, "logs")).Select(File.ReadAllText)));

        var again = await mcp.CallAsync("sonar_set_status", Args(("previewId", (string)preview.Body!["previewId"]!)));
        Assert.True(again.IsError);
        Assert.Contains("unknown or expired", again.Text);
    }

    [Fact]
    public async Task Single_comment_is_written_at_once()
    {
        var (sim, mcp) = await StartAsync();
        await using var _ = sim;
        await using var __ = mcp;

        var result = await mcp.CallAsync("sonar_comment", Args(("findingKey", "AX1"), ("text", "Checked – input is validated upstream.")));

        Assert.False(result.IsError, result.Text);
        Assert.StartsWith("comment 1 finding in SHOP: 1 done", result.Summary);
        var write = Assert.Single(sim.Writes);
        Assert.Equal(("add_comment", "[AI-assisted review] Checked – input is validated upstream."), (write.Endpoint, write.Comment));
    }

    [Fact]
    public async Task Limit_switch_and_approval_guard_the_write()
    {
        var (sim, mcp) = await StartAsync(mode: "Ask", settings: new JsonObject { ["MaxWriteFindings"] = 2 });
        await using var _ = sim;
        await using var __ = mcp;

        var tooMany = await mcp.CallAsync("sonar_set_status", AcceptRule());
        Assert.True(tooMany.IsError);
        Assert.Equal("3 findings match – more than the limit of 2 per job. Narrow the filter (projects, severity, branch).", tooMany.Text);

        var switchOff = await mcp.CallAsync("sonar_set_status", Args(("findingKey", "BX1"), ("action", "accept"), ("comment", "x")));
        Assert.True(switchOff.IsError);
        Assert.Equal("Blocked for OPS (write switch off).", switchOff.Text);

        var noManager = await mcp.CallAsync("sonar_set_status", Args(("findingKey", "AX1"), ("action", "accept"), ("comment", "x")));
        Assert.True(noManager.IsError);
        Assert.StartsWith("SonarQube MCP Manager not running – approval not possible", noManager.Text);
        Assert.Empty(sim.Writes);
    }

    [Fact]
    public async Task Browse_token_may_comment_but_not_change_the_status()
    {
        var (sim, mcp) = await StartAsync(SimulatorOptions.BrowseToken);
        await using var _ = sim;
        await using var __ = mcp;

        var blocked = await mcp.CallAsync("sonar_set_status", Args(("findingKey", "AX1"), ("action", "accept"), ("comment", "x")));
        Assert.True(blocked.IsError);
        Assert.Equal("Blocked for SHOP (token may not change the status – Administer Issues missing).", blocked.Text);

        var comment = await mcp.CallAsync("sonar_comment", Args(("findingKey", "AX1"), ("text", "noted")));
        Assert.False(comment.IsError, comment.Text);
        Assert.Single(sim.Writes);
    }

    [Fact]
    public async Task Transition_without_right_fails_when_rights_are_unknown()
    {
        var (sim, mcp) = await StartAsync(SimulatorOptions.BrowseToken, connectionTest: false);
        await using var _ = sim;
        await using var __ = mcp;

        var result = await mcp.CallAsync("sonar_set_status", Args(("findingKey", "AX1"), ("action", "accept"), ("comment", "x")));

        Assert.False(result.IsError, result.Text);
        Assert.Contains("1 skipped", result.Summary);
        Assert.Contains("transition not allowed", result.Text);
        Assert.Empty(sim.Writes);

        // The simulator itself refuses a transition without Administer Issues, like SonarQube.
        using var http = new HttpClient { BaseAddress = sim.BaseUrl };
        http.DefaultRequestHeaders.Authorization = new("Bearer", SimulatorOptions.BrowseToken);
        using var response = await http.PostAsync("api/issues/do_transition",
            new FormUrlEncodedContent([new("issue", "AX1"), new("transition", "accept")]), TestContext.Current.CancellationToken);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }
}
