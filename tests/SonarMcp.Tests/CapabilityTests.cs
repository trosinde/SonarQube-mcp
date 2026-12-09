using SonarMcp.Core.Sonar;

namespace SonarMcp.Tests;

public sealed class CapabilityTests
{
    [Theory]
    [InlineData("9.9.4.87374", "legacy", "BLOCKER,CRITICAL,MAJOR,MINOR,INFO", "wontfix", false)]
    [InlineData("10.1.0.73491", "legacy", "BLOCKER,CRITICAL,MAJOR,MINOR,INFO", "wontfix", false)]
    [InlineData("10.2.0.77647", "mqr", "HIGH,MEDIUM,LOW", "wontfix", false)]
    [InlineData("10.4.1.88267", "mqr", "HIGH,MEDIUM,LOW", "accept", true)]
    [InlineData("10.7.0.96327", "mqr", "HIGH,MEDIUM,LOW", "accept", true)]
    [InlineData("10.8.0.100206", "mqr", "BLOCKER,HIGH,MEDIUM,LOW,INFO", "accept", true)]
    [InlineData("2025.1.0.102418", "mqr", "BLOCKER,HIGH,MEDIUM,LOW,INFO", "accept", true)]
    [InlineData("25.1.0.102122", "mqr", "BLOCKER,HIGH,MEDIUM,LOW,INFO", "accept", true)]
    public void Version_decides_model_severities_and_transitions(string version, string model, string severities, string accept, bool issueStatuses)
    {
        var c = ServerCapabilities.From(version, "community");
        Assert.Equal(model, c.ModelName);
        Assert.Equal(severities, string.Join(",", c.Severities));
        Assert.Equal(accept, c.AcceptTransition);
        Assert.Equal(issueStatuses, c.HasIssueStatuses);
    }

    [Theory]
    [InlineData("community", false, false)]
    [InlineData("developer", true, false)]
    [InlineData("enterprise", true, true)]
    [InlineData("datacenter", true, true)]
    [InlineData(null, false, false)]
    public void Edition_decides_applications_and_portfolios(string? edition, bool apps, bool portfolios)
    {
        var c = ServerCapabilities.From("10.8.0.1", edition);
        Assert.Equal(apps, c.HasApplications);
        Assert.Equal(portfolios, c.HasPortfolios);
    }

    [Theory]
    [InlineData("Vulnerability", Category.Security)]
    [InlineData("security", Category.Security)]
    [InlineData("BUG", Category.Reliability)]
    [InlineData("Code Smell", Category.Maintainability)]
    [InlineData("CODE_SMELL", Category.Maintainability)]
    [InlineData("maintainability", Category.Maintainability)]
    public void Legacy_category_names_map_to_the_unified_model(string input, Category expected) =>
        Assert.Equal(expected, Categories.Parse(input));

    [Fact]
    public void Severities_are_not_converted_between_models()
    {
        var modern = ServerCapabilities.From("10.8.0.1", null);
        Assert.Null(modern.NormalizeSeverity("CRITICAL"));
        Assert.Equal("HIGH", modern.NormalizeSeverity("high"));
        var legacy = ServerCapabilities.From("9.9.0.1", null);
        Assert.Null(legacy.NormalizeSeverity("HIGH"));
        Assert.Equal("MAJOR", legacy.NormalizeSeverity("Major"));
    }
}

public sealed class TransitionTests
{
    [Theory]
    [InlineData("9.9.4.87374", WriteAction.Accept, "wontfix")]
    [InlineData("10.3.0.1", WriteAction.Accept, "wontfix")]
    [InlineData("10.4.0.1", WriteAction.Accept, "accept")]
    [InlineData("2025.1.0.102418", WriteAction.Accept, "accept")]
    [InlineData("9.9.4.87374", WriteAction.FalsePositive, "falsepositive")]
    [InlineData("10.8.0.1", WriteAction.Reopen, "reopen")]
    [InlineData("10.8.0.1", WriteAction.Comment, null)]
    public void Transition_per_action_and_version(string version, WriteAction action, string? expected)
    {
        Assert.Equal(expected, ServerCapabilities.From(version, "developer").TransitionFor(action));
    }
}
