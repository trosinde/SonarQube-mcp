using System.Text.Json;
using SonarMcp.Core.Infrastructure;

namespace SonarMcp.Core.Instances;

/// <summary>Tunable limits from config.json. Every value has a default; the file is optional.</summary>
public sealed record ServerSettings
{
    /// <summary>Project list and matrix stay in memory this long.</summary>
    public int MatrixCacheMinutes { get; init; } = 5;

    /// <summary>Rule descriptions on disk, shared by all AI sessions.</summary>
    public int RuleCacheHours { get; init; } = 24;

    public int MaxParallelRequests { get; init; } = 4;

    public int TimeoutSeconds { get; init; } = 30;

    /// <summary>Size budget of one sonar_analyze_rule page in characters.</summary>
    public int PageBudgetChars { get; init; } = 60_000;

    public int MaxBranchesPerProject { get; init; } = 20;

    /// <summary>Rules listed by sonar_findings_by_rule (by severity, then count).</summary>
    public int MaxRules { get; init; } = 50;

    public static ServerSettings Load(AppPaths paths)
    {
        if (!File.Exists(paths.SettingsFile))
        {
            return new ServerSettings();
        }

        try
        {
            return JsonSerializer.Deserialize<ServerSettings>(File.ReadAllText(paths.SettingsFile), Json.File) ?? new ServerSettings();
        }
        catch (JsonException ex)
        {
            throw new ConfigurationException($"config.json is invalid: {ex.Message}", ex);
        }
    }
}
