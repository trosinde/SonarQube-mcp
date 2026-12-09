using System.Text.Json.Serialization;
using SonarMcp.Core.Sonar;

namespace SonarMcp.Core.Instances;

/// <summary>One SonarQube server. Holds no secret: the token lives DPAPI-encrypted under secrets\.</summary>
public sealed class Instance
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Short name used by the tools' "instance" parameter, e.g. "PROD".</summary>
    public string Name { get; set; } = "";

    /// <summary>Base URL without trailing slash, e.g. https://sonar.example.local.</summary>
    public string Url { get; set; } = "";

    /// <summary>Plain HTTP was confirmed explicitly for this instance (test servers only).</summary>
    public bool AllowHttp { get; set; }

    public bool IsDefault { get; set; }

    /// <summary>Expiry of the stored token as entered or reported by SonarQube; null = unknown / never.</summary>
    public DateTimeOffset? TokenExpiresAt { get; set; }

    /// <summary>Days before expiry from which the Manager warns (yellow, tray reminder).</summary>
    public int ReminderDays { get; set; } = 7;

    /// <summary>Version and edition seen on the last connection test or server start.</summary>
    public DetectedServer? Detected { get; set; }

    /// <summary>Projects marked not visible: every call for them is refused with "no access".</summary>
    public List<string> HiddenProjects { get; set; } = [];

    /// <summary>Projects whose write switch is on (Phase 2). New projects start with the switch off.</summary>
    public List<string> WriteEnabledProjects { get; set; } = [];

    /// <summary>Read and Write per project as found by the last connection test (project key → rights).</summary>
    public Dictionary<string, ProjectRights> ProjectRights { get; set; } = [];

    /// <summary>Last 401 from SonarQube; cleared by the next successful call.</summary>
    public DateTimeOffset? LastAuthFailure { get; set; }

    [JsonIgnore]
    public Uri BaseUri => new(Url.TrimEnd('/') + "/");

    public bool IsHidden(string projectKey) => HiddenProjects.Contains(projectKey, StringComparer.OrdinalIgnoreCase);

    public bool AllowsWrite(string projectKey) => WriteEnabledProjects.Contains(projectKey, StringComparer.OrdinalIgnoreCase);

    /// <summary>Rights of a project; "?" for both when it was not checked yet.</summary>
    public ProjectRights RightsFor(string projectKey) =>
        ProjectRights.FirstOrDefault(kv => kv.Key.Equals(projectKey, StringComparison.OrdinalIgnoreCase)).Value ?? Instances.ProjectRights.Unknown;

    /// <summary>Turns the write switch of a project on or off.</summary>
    public void SetWrite(string projectKey, bool on)
    {
        WriteEnabledProjects.RemoveAll(p => p.Equals(projectKey, StringComparison.OrdinalIgnoreCase));
        if (on)
        {
            WriteEnabledProjects.Add(projectKey);
        }
    }

    public Instance Clone() => new()
    {
        Id = Id,
        Name = Name,
        Url = Url,
        AllowHttp = AllowHttp,
        IsDefault = IsDefault,
        TokenExpiresAt = TokenExpiresAt,
        ReminderDays = ReminderDays,
        Detected = Detected,
        HiddenProjects = [.. HiddenProjects],
        WriteEnabledProjects = [.. WriteEnabledProjects],
        ProjectRights = new(ProjectRights),
        LastAuthFailure = LastAuthFailure,
    };
}

/// <summary>Values of a project right: yes, no, n/a (no open finding to check) or ? (not checked yet).</summary>
public static class RightValue
{
    public const string Yes = "yes";
    public const string No = "no";
    public const string NotApplicable = "n/a";
    public const string Unknown = "?";
}

/// <summary>Effective rights of the token on one project, from the connection test (GET only).</summary>
public sealed record ProjectRights(string Read, string Write, DateTimeOffset? CheckedAt)
{
    public static readonly ProjectRights Unknown = new(RightValue.Unknown, RightValue.Unknown, null);

    /// <summary>Write from the transitions SonarQube offers on one open finding.</summary>
    public static string WriteFromTransitions(IEnumerable<string> transitions) =>
        transitions.Any(t => t is "accept" or "wontfix" or "falsepositive") ? RightValue.Yes : RightValue.No;
}

/// <summary>Version and edition of a SonarQube server as detected (api/server/version, api/navigation/global).</summary>
public sealed record DetectedServer(string Version, string? Edition, DateTimeOffset DetectedAt)
{
    [JsonIgnore]
    public ServerCapabilities Capabilities => ServerCapabilities.From(Version, Edition);
}

/// <summary>Content of instances.json.</summary>
public sealed class InstanceFile
{
    public int Version { get; set; } = 1;

    public List<Instance> Instances { get; set; } = [];
}
