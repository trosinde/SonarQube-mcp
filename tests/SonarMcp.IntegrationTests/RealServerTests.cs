using System.Text.Json.Nodes;

namespace SonarMcp.IntegrationTests;

/// <summary>
/// The same end-to-end path against a real SonarQube (integration.yml: Community Build in a container
/// with tests/integration-project analysed). Skipped unless SONARMCP_IT_URL, SONARMCP_IT_TOKEN and
/// SONARMCP_IT_PROJECT are set. Assertions are generic: the analysers decide the exact findings.
/// </summary>
public sealed class RealServerTests
{
    private static readonly string? Url = Environment.GetEnvironmentVariable("SONARMCP_IT_URL");
    private static readonly string? Token = Environment.GetEnvironmentVariable("SONARMCP_IT_TOKEN");
    private static readonly string? Project = Environment.GetEnvironmentVariable("SONARMCP_IT_PROJECT");

    private static void SkipWithoutServer() =>
        Assert.SkipWhen(string.IsNullOrEmpty(Url) || string.IsNullOrEmpty(Token) || string.IsNullOrEmpty(Project),
            "No real SonarQube configured (SONARMCP_IT_URL, SONARMCP_IT_TOKEN, SONARMCP_IT_PROJECT).");

    private static async Task<McpProcess> StartAsync()
    {
        var mcp = new McpProcess();
        await mcp.AddInstanceAsync("IT", new Uri(Url!), Token!, isDefault: true);
        return mcp;
    }

    [Fact]
    public async Task Connection_test_detects_the_server()
    {
        SkipWithoutServer();
        await using var mcp = await StartAsync();
        var (exit, output, error) = await mcp.RunCliAsync(["instance", "test", "IT"]);
        Assert.True(exit == 0, error);
        Assert.Contains("SonarQube ", output);
        Assert.DoesNotContain("Projects the token can browse: 0", output);
        Assert.DoesNotContain(Token!, output + error);
    }

    [Fact]
    public async Task All_tools_end_to_end()
    {
        SkipWithoutServer();
        await using var mcp = await StartAsync();
        await mcp.StartAsync();
        var projects = new JsonArray(Project!);

        var overview = await mcp.CallAsync("sonar_overview", new JsonObject { ["projects"] = projects.DeepClone() });
        Assert.False(overview.IsError, overview.Text);
        Assert.Contains("1 project", overview.Summary);
        Assert.DoesNotContain(" 0 open findings", overview.Summary);

        var branches = await mcp.CallAsync("sonar_list_branches", new JsonObject { ["projects"] = projects.DeepClone() });
        Assert.False(branches.IsError, branches.Text);

        var byRule = await mcp.CallAsync("sonar_findings_by_rule", new JsonObject { ["projects"] = projects.DeepClone() });
        Assert.False(byRule.IsError, byRule.Text);
        var rule = byRule.Body!["rules"]!.AsArray()[0]!;
        var ruleKey = rule["key"]!.GetValue<string>();
        Assert.False(string.IsNullOrEmpty(rule["name"]?.GetValue<string>()), "rule name from api/rules/show");

        var analyze = await mcp.CallAsync("sonar_analyze_rule", new JsonObject { ["ruleKey"] = ruleKey, ["projects"] = projects.DeepClone() });
        Assert.False(analyze.IsError, analyze.Text);
        var file = analyze.Body!["files"]!.AsArray()[0]!;
        Assert.False(string.IsNullOrEmpty(file["code"]?.GetValue<string>()), "code from api/sources/lines");
        var findingKey = file["findings"]!.AsArray()[0]!["key"]!.GetValue<string>();

        var finding = await mcp.CallAsync("sonar_get_finding", new JsonObject { ["findingKey"] = findingKey });
        Assert.False(finding.IsError, finding.Text);
        Assert.Contains(ruleKey, finding.Text);

        Assert.DoesNotContain(Token!, mcp.Stderr);
    }
}
