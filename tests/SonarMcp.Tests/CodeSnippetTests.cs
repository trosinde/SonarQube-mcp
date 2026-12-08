using SonarMcp.Core.Tools;

namespace SonarMcp.Tests;

public sealed class CodeSnippetTests
{
    [Fact]
    public void Close_findings_share_one_window()
    {
        var w = CodeSnippets.Windows([10, 12, 40], 2);
        Assert.Equal([(8, 14), (38, 42)], w);
    }

    [Fact]
    public void Windows_close_together_are_fetched_with_one_request()
    {
        Assert.Single(CodeSnippets.FetchRanges([(8, 14), (38, 42)]));
        Assert.Equal(2, CodeSnippets.FetchRanges([(1, 5), (500, 505)]).Count);
    }

    [Fact]
    public void Finding_lines_are_marked()
    {
        var text = CodeSnippets.Render([(9, 11)], new Dictionary<int, string> { [9] = "a", [10] = "b", [11] = "c" }, new HashSet<int> { 10 });
        Assert.Equal("  9 | a\n>10 | b\n 11 | c\n", text);
    }
}
