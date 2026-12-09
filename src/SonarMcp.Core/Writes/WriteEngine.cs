using SonarMcp.Core.Sonar;

namespace SonarMcp.Core.Writes;

/// <summary>A finding to write, with the update date seen by the dry run (null: no overwrite check).</summary>
public sealed record WriteTarget(string Key, string Project, DateTimeOffset? SeenUpdateDate);

public static class WriteReasons
{
    public const string NotFound = "not found";
    public const string Changed = "changed since the dry run";
    public const string TransitionNotAllowed = "transition not allowed";
    public const string NotChanged = "SonarQube did not change the finding";
    public const string StatusChangedSinceJob = "status changed since the job";
}

public static class WriteActions
{
    /// <summary>Name in tool arguments, answers and job files.</summary>
    public static string Name(this WriteAction a) => a switch
    {
        WriteAction.Accept => "accept",
        WriteAction.FalsePositive => "false_positive",
        WriteAction.Reopen => "reopen",
        _ => "comment",
    };

    public static WriteAction? Parse(string? value) =>
        (value ?? "").Trim().ToLowerInvariant().Replace('-', '_') switch
        {
            "accept" => WriteAction.Accept,
            "false_positive" or "falsepositive" => WriteAction.FalsePositive,
            "reopen" => WriteAction.Reopen,
            "comment" => WriteAction.Comment,
            _ => null,
        };

    /// <summary>"accept 19 findings in SHOP", "comment on 3 findings in SHOP, OPS", "mark 2 findings in SHOP as false positive".</summary>
    public static string Phrase(this WriteAction a, int count, string where) => a switch
    {
        WriteAction.Comment => $"comment on {Findings(count)} in {where}",
        WriteAction.FalsePositive => $"mark {Findings(count)} in {where} as false positive",
        _ => $"{a.Name()} {Findings(count)} in {where}",
    };

    private static string Findings(int n) => n == 1 ? "1 finding" : $"{n} findings";

    /// <summary>True when the finding already has the status the action leads to (comments: never).</summary>
    public static bool IsInTarget(this WriteAction a, string? status, string? resolution) => a switch
    {
        WriteAction.Accept => status is "ACCEPTED" || resolution is "WONTFIX",
        WriteAction.FalsePositive => status is "FALSE_POSITIVE" || resolution is "FALSE-POSITIVE",
        WriteAction.Reopen => status is "OPEN" or "REOPENED" or "CONFIRMED" && resolution is null,
        _ => false,
    };
}

/// <summary>
/// Writes comments and transitions: reads the findings again, skips changed, missing and
/// not-allowed ones, writes the rest (one finding: add_comment + do_transition; several:
/// bulk_change per 500) and reads once more to report done, skipped or failed per finding.
/// Shared by the write tools and the Undo in the Manager.
/// </summary>
public sealed class WriteEngine(ISonarClient client, ISonarWriter writer)
{
    public const int ReadChunk = 500;

    /// <summary>Current state of the findings (GET, 500 keys per request); missing keys are absent.</summary>
    public async Task<Dictionary<string, SonarIssue>> ReadAsync(IReadOnlyList<string> keys, string? branch, string? pullRequest, CancellationToken ct)
    {
        var result = new Dictionary<string, SonarIssue>(StringComparer.Ordinal);
        foreach (var chunk in keys.Distinct(StringComparer.Ordinal).Chunk(ReadChunk))
        {
            var page = await client.SearchIssuesAsync(new IssueQuery
            {
                IssueKeys = chunk,
                Branch = branch,
                PullRequest = pullRequest,
                OnlyOpen = false,
                WithTransitions = true,
                PageSize = ReadChunk,
            }, ct).ConfigureAwait(false);
            foreach (var issue in page.Issues)
            {
                result[issue.Key] = issue;
            }
        }

        return result;
    }

    /// <param name="mustBeIn">Undo only: skip findings no longer in this action's target status.</param>
    public async Task<IReadOnlyList<JobFinding>> ExecuteAsync(IReadOnlyList<WriteTarget> targets, WriteAction action, string? comment,
        string? branch, string? pullRequest, CancellationToken ct, WriteAction? mustBeIn = null)
    {
        var transition = client.Capabilities.TransitionFor(action);
        var before = await ReadAsync(targets.Select(t => t.Key).ToList(), branch, pullRequest, ct).ConfigureAwait(false);
        var results = new Dictionary<string, JobFinding>(StringComparer.Ordinal);
        var toWrite = new List<WriteTarget>();
        foreach (var t in targets)
        {
            if (!before.TryGetValue(t.Key, out var now))
            {
                results[t.Key] = new JobFinding(t.Key, t.Project, WriteResult.Skipped, WriteReasons.NotFound);
                continue;
            }

            JobFinding Skip(string reason) => new(t.Key, t.Project, WriteResult.Skipped, reason, now.Status, now.Resolution);
            if (t.SeenUpdateDate is not null && now.UpdateDate != t.SeenUpdateDate)
            {
                results[t.Key] = Skip(WriteReasons.Changed);
            }
            else if (mustBeIn is { } target && !target.IsInTarget(now.Status, now.Resolution))
            {
                results[t.Key] = Skip(WriteReasons.StatusChangedSinceJob);
            }
            else if (transition is not null && !now.Transitions.Contains(transition, StringComparer.OrdinalIgnoreCase))
            {
                results[t.Key] = Skip(WriteReasons.TransitionNotAllowed);
            }
            else
            {
                toWrite.Add(t);
            }
        }

        var failed = new Dictionary<string, string>(StringComparer.Ordinal);
        if (toWrite.Count == 1)
        {
            var key = toWrite[0].Key;
            try
            {
                if (comment is not null)
                {
                    await writer.AddCommentAsync(key, comment, ct).ConfigureAwait(false);
                }

                if (transition is not null)
                {
                    await writer.DoTransitionAsync(key, transition, ct).ConfigureAwait(false);
                }
            }
            catch (SonarApiException ex)
            {
                failed[key] = ex.Message;
            }
        }
        else
        {
            foreach (var chunk in toWrite.Select(t => t.Key).Chunk(SonarWriter.MaxBulkKeys))
            {
                try
                {
                    await writer.BulkChangeAsync(chunk, transition, comment, ct).ConfigureAwait(false);
                }
                catch (SonarApiException ex)
                {
                    foreach (var key in chunk)
                    {
                        failed[key] = ex.Message;
                    }
                }
            }
        }

        var written = toWrite.Where(t => !failed.ContainsKey(t.Key)).Select(t => t.Key).ToList();
        Dictionary<string, SonarIssue>? after = null;
        if (written.Count > 0)
        {
            try
            {
                after = await ReadAsync(written, branch, pullRequest, ct).ConfigureAwait(false);
            }
            catch (SonarApiException)
            {
                // The write went through; without the re-read the requests' success decides.
            }
        }

        foreach (var t in toWrite)
        {
            var old = before[t.Key];
            if (failed.TryGetValue(t.Key, out var error))
            {
                results[t.Key] = new JobFinding(t.Key, t.Project, WriteResult.Failed, error, old.Status, old.Resolution);
                continue;
            }

            var changed = after is null
                || (after.TryGetValue(t.Key, out var now) && (transition is null ? now.UpdateDate != old.UpdateDate || now.Comments.Count > old.Comments.Count : action.IsInTarget(now.Status, now.Resolution)));
            results[t.Key] = changed
                ? new JobFinding(t.Key, t.Project, WriteResult.Done, null, old.Status, old.Resolution)
                : new JobFinding(t.Key, t.Project, WriteResult.Failed, WriteReasons.NotChanged, old.Status, old.Resolution);
        }

        return targets.Select(t => results[t.Key]).ToList();
    }
}
