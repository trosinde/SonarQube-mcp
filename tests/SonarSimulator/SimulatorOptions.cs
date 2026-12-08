namespace SonarSimulator;

/// <summary>What a token may do on the simulator.</summary>
public enum TokenProfile
{
    /// <summary>Browse on every project except those in <see cref="SimulatorOptions.NoAccessProjects"/>.</summary>
    Browse,

    /// <summary>Browse plus Administer Issues on every project (needed for Phase 2 status changes).</summary>
    Admin,

    /// <summary>Expired or revoked: every request answers 401.</summary>
    Expired,
}

/// <summary>
/// Variant of the simulated server. All values are placeholders; nothing here belongs to a real server.
/// </summary>
public sealed record SimulatorOptions
{
    /// <summary>Well-known tokens of the simulator. They are fake and only valid here.</summary>
    public const string BrowseToken = "sim-browse-token";
    public const string AdminToken = "sim-admin-token";
    public const string NoAccessToken = "sim-noaccess-token";
    public const string ExpiredToken = "sim-expired-token";

    /// <summary>Server version as api/server/version answers it, e.g. 10.8.0.100206, 10.4.1.88267, 9.9.8.100196, 2025.1.0.102418.</summary>
    public string Version { get; init; } = "10.8.0.100206";

    /// <summary>community, developer, enterprise or datacenter.</summary>
    public string Edition { get; init; } = "enterprise";

    /// <summary>Token → profile. The no-access token is a Browse token without access to <see cref="NoAccessProjects"/>.</summary>
    public IReadOnlyDictionary<string, TokenProfile> Tokens { get; init; } = new Dictionary<string, TokenProfile>
    {
        [BrowseToken] = TokenProfile.Browse,
        [AdminToken] = TokenProfile.Admin,
        [NoAccessToken] = TokenProfile.Browse,
        [ExpiredToken] = TokenProfile.Expired,
    };

    /// <summary>Projects the <see cref="NoAccessToken"/> cannot see.</summary>
    public IReadOnlySet<string> NoAccessProjects { get; init; } = new HashSet<string> { "OPS" };

    /// <summary>Number of generated extra findings in project BULK (rule py:S1481) to reach the 10,000 search limit; 0 = no BULK project.</summary>
    public int BulkIssues { get; init; }

    /// <summary>Delay added to every answer.</summary>
    public TimeSpan Latency { get; init; } = TimeSpan.Zero;

    /// <summary>
    /// Reject parameters the simulated version does not know (400). Real SonarQube ignores them; the
    /// simulator is strict so that version-dependent parameter mapping is tested.
    /// </summary>
    public bool StrictParameters { get; init; } = true;

    public (int Major, int Minor) ParsedVersion
    {
        get
        {
            var parts = Version.Split('.');
            var major = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
            var minor = parts.Length > 1 ? int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) : 0;
            return major >= 2025 || (major >= 25 && major < 1000) ? (99, 0) : (major, minor);
        }
    }

    public bool AtLeast(int major, int minor) => ParsedVersion.CompareTo((major, minor)) >= 0;

    /// <summary>impacts and impact filters exist from 10.2.</summary>
    public bool HasImpacts => AtLeast(10, 2);

    /// <summary>issueStatuses filter and field from 10.4.</summary>
    public bool HasIssueStatuses => AtLeast(10, 4);

    /// <summary>Impact severities BLOCKER and INFO from 10.8.</summary>
    public bool HasBlockerInfoImpacts => AtLeast(10, 8);

    /// <summary>Branches and pull requests need Developer Edition or higher.</summary>
    public bool HasBranches => Edition is not "community";
}
