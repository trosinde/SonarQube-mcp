using System.Text.Json.Nodes;
using SonarMcp.Core.Tools;

namespace SonarMcp.Tests;

public sealed class OutputTests
{
    [Fact]
    public void Answers_are_one_summary_line_and_compact_json_without_empty_fields()
    {
        var text = Output.Format("2 findings", new JsonObject
        {
            ["a"] = 1,
            ["empty"] = "",
            ["none"] = null,
            ["list"] = new JsonArray(),
            ["nested"] = new JsonObject { ["x"] = new JsonArray(new JsonObject()) },
            ["zero"] = 0,
        });

        var lines = text.Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.Equal("2 findings", lines[0]);
        Assert.Equal("{\"a\":1,\"zero\":0}", lines[1]);
    }
}
