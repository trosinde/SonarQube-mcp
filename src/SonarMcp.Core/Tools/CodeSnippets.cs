using System.Globalization;
using System.Text;
using SonarMcp.Core.Sonar;

namespace SonarMcp.Core.Tools;

/// <summary>Code around findings: one source request per file (or per distant cluster), lines marked with "&gt;".</summary>
internal static class CodeSnippets
{
    public const int MaxLineLength = 240;

    /// <summary>Windows that are further apart than this are fetched separately.</summary>
    public const int MaxGap = 200;

    public static IReadOnlyList<(int From, int To)> Windows(IEnumerable<int> lines, int context)
    {
        var result = new List<(int From, int To)>();
        foreach (var line in lines.Where(l => l > 0).Distinct().Order())
        {
            var from = Math.Max(1, line - context);
            var to = line + context;
            if (result.Count > 0 && from <= result[^1].To + 1)
            {
                result[^1] = (result[^1].From, Math.Max(result[^1].To, to));
            }
            else
            {
                result.Add((from, to));
            }
        }

        return result;
    }

    /// <summary>Groups windows into fetch ranges: close windows share one request.</summary>
    public static IReadOnlyList<(int From, int To)> FetchRanges(IReadOnlyList<(int From, int To)> windows)
    {
        var result = new List<(int From, int To)>();
        foreach (var w in windows)
        {
            if (result.Count > 0 && w.From - result[^1].To <= MaxGap)
            {
                result[^1] = (result[^1].From, w.To);
            }
            else
            {
                result.Add(w);
            }
        }

        return result;
    }

    public static async Task<string> LoadAsync(ISonarClient client, string component, IReadOnlyCollection<int> findingLines, int context, string? branch, string? pullRequest, CancellationToken ct)
    {
        var windows = Windows(findingLines, context);
        if (windows.Count == 0)
        {
            return "";
        }

        var lines = new Dictionary<int, string>();
        foreach (var (from, to) in FetchRanges(windows))
        {
            foreach (var l in await client.GetSourceLinesAsync(component, from, to, branch, pullRequest, ct).ConfigureAwait(false))
            {
                lines[l.Line] = l.Code;
            }
        }

        return Render(windows, lines, findingLines.ToHashSet());
    }

    public static string Render(IReadOnlyList<(int From, int To)> windows, IReadOnlyDictionary<int, string> lines, IReadOnlySet<int> marked)
    {
        var sb = new StringBuilder();
        var width = windows.Count == 0 ? 1 : windows[^1].To.ToString(CultureInfo.InvariantCulture).Length;
        foreach (var (from, to) in windows)
        {
            if (sb.Length > 0)
            {
                sb.Append("...\n");
            }

            for (var n = from; n <= to; n++)
            {
                if (!lines.TryGetValue(n, out var code))
                {
                    continue;
                }

                code = code.TrimEnd();
                if (code.Length > MaxLineLength)
                {
                    code = code[..MaxLineLength] + " …";
                }

                sb.Append(marked.Contains(n) ? '>' : ' ')
                  .Append(n.ToString(CultureInfo.InvariantCulture).PadLeft(width))
                  .Append(" | ")
                  .Append(code)
                  .Append('\n');
            }
        }

        return sb.ToString();
    }
}
