using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using SonarMcp.Core.Infrastructure;

namespace SonarMcp.Core.Writes;

public static class WriteResult
{
    public const string Done = "done";
    public const string Skipped = "skipped";
    public const string Failed = "failed";
}

public static class WriteStep
{
    public const string DryRun = "dry run";
    public const string Execute = "execute";
    public const string Undo = "undo";
}

/// <summary>One finding of a job: result, reason and the status before the job (for Undo).</summary>
public sealed record JobFinding(string Key, string Project, string Result, string? Reason = null, string? StatusBefore = null, string? ResolutionBefore = null);

/// <summary>
/// Record of one write job under jobs\. Holds metadata and finding keys only – never the comment
/// text or code.
/// </summary>
public sealed record WriteJob
{
    public required string JobId { get; init; }

    public DateTimeOffset Time { get; init; }

    public string Client { get; init; } = "";

    public string Tool { get; init; } = "";

    /// <summary>"execute" or "undo".</summary>
    public string Step { get; init; } = WriteStep.Execute;

    public string InstanceId { get; init; } = "";

    public string Instance { get; init; } = "";

    public string? Branch { get; init; }

    public string? PullRequest { get; init; }

    /// <summary>comment, accept, false_positive or reopen.</summary>
    public string Action { get; init; } = "";

    public string? Transition { get; init; }

    public string? PreviewId { get; init; }

    public string? Rule { get; init; }

    /// <summary>For an undo job: the job it reverts.</summary>
    public string? UndoOf { get; init; }

    /// <summary>Set on a job that was undone: the undo job.</summary>
    public string? UndoneBy { get; init; }

    public IReadOnlyList<JobFinding> Findings { get; init; } = [];

    public int Done => Findings.Count(f => f.Result == WriteResult.Done);

    public int Skipped => Findings.Count(f => f.Result == WriteResult.Skipped);

    public int Failed => Findings.Count(f => f.Result == WriteResult.Failed);

    [JsonIgnore]
    public IReadOnlyList<string> Projects => Findings.Select(f => f.Project).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>A status job with done findings that was not undone yet.</summary>
    [JsonIgnore]
    public bool CanUndo => Step == WriteStep.Execute && Action is "accept" or "false_positive" && UndoneBy is null && Done > 0;
}

/// <summary>Job files jobs\&lt;jobId&gt;.json, written atomically; kept 30 days.</summary>
public sealed class JobStore(AppPaths paths, TimeProvider? time = null)
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public static string NewId() => "j-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();

    private string MutexName => $@"Local\SonarMcp-jobs-{paths.RootHash}";

    public string FileFor(string jobId) => Path.Combine(paths.JobsDirectory, jobId + ".json");

    public void Save(WriteJob job) => FileUtil.WithMutex(MutexName, () =>
    {
        Directory.CreateDirectory(paths.JobsDirectory);
        FileUtil.WriteAllTextAtomic(FileFor(job.JobId), JsonSerializer.Serialize(job, Json.File));
    });

    public WriteJob? Get(string jobId)
    {
        if (jobId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || jobId.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        return Read(FileFor(jobId));
    }

    /// <summary>All jobs, newest first.</summary>
    public IReadOnlyList<WriteJob> List()
    {
        if (!Directory.Exists(paths.JobsDirectory))
        {
            return [];
        }

        return Directory.EnumerateFiles(paths.JobsDirectory, "j-*.json")
            .Select(Read)
            .Where(j => j is not null)
            .Select(j => j!)
            .OrderByDescending(j => j.Time)
            .ToList();
    }

    /// <summary>Marks a job as undone by <paramref name="undoJobId"/>.</summary>
    public void MarkUndone(string jobId, string undoJobId) => FileUtil.WithMutex(MutexName, () =>
    {
        var job = Read(FileFor(jobId));
        if (job is not null)
        {
            FileUtil.WriteAllTextAtomic(FileFor(jobId), JsonSerializer.Serialize(job with { UndoneBy = undoJobId }, Json.File));
        }
    });

    /// <summary>Deletes job files older than 30 days. Returns the number deleted.</summary>
    public int Cleanup()
    {
        if (!Directory.Exists(paths.JobsDirectory))
        {
            return 0;
        }

        var oldest = _time.GetUtcNow() - Retention;
        var deleted = 0;
        foreach (var file in Directory.EnumerateFiles(paths.JobsDirectory, "j-*.json"))
        {
            var time = Read(file)?.Time ?? new DateTimeOffset(File.GetLastWriteTimeUtc(file), TimeSpan.Zero);
            if (time < oldest)
            {
                try
                {
                    File.Delete(file);
                    deleted++;
                }
                catch (IOException)
                {
                }
            }
        }

        return deleted;
    }

    private static WriteJob? Read(string file)
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<WriteJob>(File.ReadAllText(file), Json.File) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
