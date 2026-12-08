using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SonarMcp.Core.Sonar;

/// <summary>Turns SonarQube HTML (rule descriptions, highlighted source lines) into plain text.</summary>
public static partial class HtmlText
{
    /// <summary>Source line markup (&lt;span class="k"&gt;…) → the code as written.</summary>
    public static string Code(string? html) =>
        string.IsNullOrEmpty(html) ? "" : WebUtility.HtmlDecode(Tag().Replace(html, ""));

    /// <summary>Rule description → readable text with paragraphs, list items and code blocks kept.</summary>
    public static string Description(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return "";
        }

        var s = html.Replace("\r", "");
        s = Pre().Replace(s, m => "\n```\n" + WebUtility.HtmlDecode(Tag().Replace(m.Groups[1].Value, "")).Trim('\n') + "\n```\n");
        s = Heading().Replace(s, m => "\n\n" + new string('#', Math.Min(4, int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))) + " ");
        s = ListItem().Replace(s, "\n- ");
        s = Block().Replace(s, "\n\n");
        s = Br().Replace(s, "\n");
        s = Tag().Replace(s, "");
        s = WebUtility.HtmlDecode(s);

        var sb = new StringBuilder();
        var inCode = false;
        foreach (var raw in s.Split('\n'))
        {
            if (raw.Trim() == "```")
            {
                inCode = !inCode;
                sb.Append("```\n");
                continue;
            }

            sb.Append(inCode ? raw.TrimEnd() : Spaces().Replace(raw, " ").Trim()).Append('\n');
        }

        return Blank().Replace(sb.ToString(), "\n\n").Trim();
    }

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"<pre[^>]*>(.*?)</pre>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Pre();

    [GeneratedRegex(@"<h([1-6])[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Heading();

    [GeneratedRegex(@"<li[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ListItem();

    [GeneratedRegex(@"</?(p|div|ul|ol|table|tr|h[1-6])[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Block();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex Br();

    [GeneratedRegex(@"[ \t]+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex Blank();
}
