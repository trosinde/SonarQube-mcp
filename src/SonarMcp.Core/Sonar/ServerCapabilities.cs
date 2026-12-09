using System.Globalization;

namespace SonarMcp.Core.Sonar;

/// <summary>Severity model of a SonarQube server: impacts (10.2+) or the legacy types/severities.</summary>
public enum SeverityModel
{
    Mqr,
    Legacy,
}

/// <summary>What a write tool does to findings.</summary>
public enum WriteAction
{
    Comment,
    Accept,
    FalsePositive,
    Reopen,
}

/// <summary>The three fixed categories. Legacy types are mapped: Vulnerability → Security, Bug → Reliability, Code Smell → Maintainability.</summary>
public enum Category
{
    Security,
    Reliability,
    Maintainability,
}

/// <summary>Which tools, parameters and values a SonarQube server supports, derived from version and edition.</summary>
public sealed record ServerCapabilities
{
    public static readonly IReadOnlyList<string> MqrSeverities = ["BLOCKER", "HIGH", "MEDIUM", "LOW", "INFO"];
    public static readonly IReadOnlyList<string> MqrSeverities102 = ["HIGH", "MEDIUM", "LOW"];
    public static readonly IReadOnlyList<string> LegacySeverities = ["BLOCKER", "CRITICAL", "MAJOR", "MINOR", "INFO"];

    public required string Version { get; init; }

    /// <summary>community, developer, enterprise, datacenter; null when unknown.</summary>
    public string? Edition { get; init; }

    public required SeverityModel Model { get; init; }

    /// <summary>Severity values in fixed order, most severe first.</summary>
    public required IReadOnlyList<string> Severities { get; init; }

    /// <summary>issueStatuses filter (OPEN, CONFIRMED, ...) exists from 10.4; before that resolved=false.</summary>
    public bool HasIssueStatuses { get; init; }

    /// <summary>Name of the "accept" transition: accept from 10.4, wontfix before.</summary>
    public string AcceptTransition { get; init; } = "accept";

    /// <summary>Transition that performs a write action; null for a plain comment.</summary>
    public string? TransitionFor(WriteAction action) => action switch
    {
        WriteAction.Accept => AcceptTransition,
        WriteAction.FalsePositive => "falsepositive",
        WriteAction.Reopen => "reopen",
        _ => null,
    };

    /// <summary>Branch and pull request analysis (Developer Edition and up); Community has the main branch only.</summary>
    public bool HasBranches => Edition is "developer" or "enterprise" or "datacenter";

    public bool HasApplications => Edition is "developer" or "enterprise" or "datacenter";

    public bool HasPortfolios => Edition is "enterprise" or "datacenter";

    public string ModelName => Model == SeverityModel.Mqr ? "mqr" : "legacy";

    public static ServerCapabilities From(string version, string? edition)
    {
        var v = ParseVersion(version);
        var mqr = v >= new Version(10, 2);
        return new ServerCapabilities
        {
            Version = version.Trim(),
            Edition = string.IsNullOrWhiteSpace(edition) ? null : edition.Trim().ToLowerInvariant(),
            Model = mqr ? SeverityModel.Mqr : SeverityModel.Legacy,
            Severities = !mqr ? LegacySeverities : v >= new Version(10, 8) ? MqrSeverities : MqrSeverities102,
            HasIssueStatuses = v >= new Version(10, 4),
            AcceptTransition = v >= new Version(10, 4) ? "accept" : "wontfix",
        };
    }

    /// <summary>"10.8.0.100206", "2025.1.0.102418" or "25.1.0.102122" (Community Build) – all numeric, so plain comparison works.</summary>
    public static Version ParseVersion(string version)
    {
        var parts = (version ?? "").Trim().Split('.', '-', ' ')
            .Select(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1)
            .TakeWhile(n => n >= 0)
            .ToList();
        return parts.Count switch
        {
            0 => new Version(0, 0),
            1 => new Version(parts[0], 0),
            _ => new Version(parts[0], parts[1]),
        };
    }

    /// <summary>Rank of a severity (0 = most severe); unknown values sort last.</summary>
    public int Rank(string severity)
    {
        var i = IndexOf(Severities, severity);
        return i < 0 ? int.MaxValue : i;
    }

    /// <summary>Normalises a user-given severity to this server's value; null when the server does not know it.</summary>
    public string? NormalizeSeverity(string input)
    {
        var s = input.Trim().ToUpperInvariant();
        return Severities.Contains(s) ? s : null;
    }

    public static int GlobalRank(string severity)
    {
        var s = severity.ToUpperInvariant();
        var i = IndexOf(MqrSeverities, s);
        if (i >= 0)
        {
            return i * 2;
        }

        i = IndexOf(LegacySeverities, s);
        return i >= 0 ? i * 2 + 1 : int.MaxValue;
    }

    private static int IndexOf(IReadOnlyList<string> list, string value)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }
}

public static class Categories
{
    public static readonly IReadOnlyList<Category> All = [Category.Security, Category.Reliability, Category.Maintainability];

    /// <summary>Software quality (MQR) or issue type (legacy) as the Web API expects it.</summary>
    public static string ApiValue(this Category c, SeverityModel model) => (c, model) switch
    {
        (Category.Security, SeverityModel.Mqr) => "SECURITY",
        (Category.Reliability, SeverityModel.Mqr) => "RELIABILITY",
        (Category.Maintainability, SeverityModel.Mqr) => "MAINTAINABILITY",
        (Category.Security, _) => "VULNERABILITY",
        (Category.Reliability, _) => "BUG",
        _ => "CODE_SMELL",
    };

    /// <summary>Accepts both models' names in any case: security, Vulnerability, code smell, CODE_SMELL ...</summary>
    public static Category? Parse(string? value) =>
        (value ?? "").Trim().Replace(' ', '_').ToUpperInvariant() switch
        {
            "SECURITY" or "VULNERABILITY" => Category.Security,
            "RELIABILITY" or "BUG" => Category.Reliability,
            "MAINTAINABILITY" or "CODE_SMELL" or "CODESMELL" => Category.Maintainability,
            _ => null,
        };
}
