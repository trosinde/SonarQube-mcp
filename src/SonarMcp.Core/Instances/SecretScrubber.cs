using System.Text;
using System.Text.RegularExpressions;

namespace SonarMcp.Core.Instances;

/// <summary>Removes tokens and Authorization values from text that may reach the AI, logs or the UI.</summary>
public static partial class SecretScrubber
{
    public const string Mask = "***";

    public static string Scrub(string text, string? token)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        if (!string.IsNullOrEmpty(token))
        {
            text = text.Replace(token, Mask, StringComparison.Ordinal);
            var basic = Convert.ToBase64String(Encoding.ASCII.GetBytes(token + ":"));
            text = text.Replace(basic, Mask, StringComparison.Ordinal);
        }

        text = SonarToken().Replace(text, Mask);
        return AuthHeader().Replace(text, "${1}" + Mask);
    }

    [GeneratedRegex(@"((?:Authorization|Basic|Bearer)\s*[:=]?\s*)[A-Za-z0-9+/=._\-]{8,}", RegexOptions.IgnoreCase)]
    private static partial Regex AuthHeader();

    /// <summary>SonarQube user/project/global tokens: squ_, sqp_, sqa_ followed by 40 hex chars.</summary>
    [GeneratedRegex(@"\bsq[upa]_[0-9a-f]{40}\b", RegexOptions.IgnoreCase)]
    private static partial Regex SonarToken();
}
