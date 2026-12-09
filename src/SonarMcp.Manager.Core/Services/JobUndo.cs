using SonarMcp.Core.Audit;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Sonar;
using SonarMcp.Core.Writes;

namespace SonarMcp.Manager.Core.Services;

/// <summary>Result of the Undo dry run: findings still in the status the job set, and the rest.</summary>
public sealed record UndoPlan(WriteJob Job, Instance Instance, IReadOnlyList<WriteTarget> Targets, int Changed);

/// <summary>
/// Undo of a status job: a dry run (GET only) finds the findings that still have the status the job
/// set; after the user's confirmation they are reopened through <see cref="WriteEngine"/> as a new job
/// with step "undo". Comment jobs cannot be undone.
/// </summary>
public sealed class JobUndo(InstanceStore instances, ProjectCatalog catalog, JobStore jobs, AuditLog audit, TimeProvider time)
{
    public const string Client = "SonarQube MCP Manager";

    public static string Comment(string jobId) => $"[AI-assisted review] Undo of job {jobId}";

    public async Task<UndoPlan> PlanAsync(string jobId, CancellationToken ct = default)
    {
        var job = jobs.Get(jobId) ?? throw new InvalidOperationException($"Job {jobId} not found.");
        if (!job.CanUndo || WriteActions.Parse(job.Action) is not { } action)
        {
            throw new InvalidOperationException(job.UndoneBy is { } by ? $"Job {jobId} was already undone (job {by})." : $"Job {jobId} cannot be undone.");
        }

        var instance = instances.GetAll().FirstOrDefault(i => i.Id == job.InstanceId)
            ?? throw new InvalidOperationException($"Instance {job.Instance} of job {jobId} no longer exists.");
        var session = await catalog.SessionAsync(instance, ct).ConfigureAwait(false);
        var done = job.Findings.Where(f => f.Result == WriteResult.Done).ToList();
        var current = await new WriteEngine(session.Client, NoWrites.Instance).ReadAsync(done.Select(f => f.Key).ToList(), job.Branch, job.PullRequest, ct).ConfigureAwait(false);
        var targets = done.Where(f => current.TryGetValue(f.Key, out var i) && action.IsInTarget(i.Status, i.Resolution))
            .Select(f => new WriteTarget(f.Key, f.Project, null))
            .ToList();
        return new UndoPlan(job, instance, targets, done.Count - targets.Count);
    }

    /// <summary>Reopens the planned findings; returns the undo job.</summary>
    public async Task<WriteJob> ExecuteAsync(UndoPlan plan, CancellationToken ct = default)
    {
        var job = plan.Job;
        var action = WriteActions.Parse(job.Action)!.Value;
        var session = await catalog.SessionAsync(plan.Instance, ct).ConfigureAwait(false);
        var writer = session.Writer ?? throw new InvalidOperationException("Writing is not available for this instance.");
        var started = time.GetTimestamp();
        var results = await new WriteEngine(session.Client, writer)
            .ExecuteAsync(plan.Targets, WriteAction.Reopen, Comment(job.JobId), job.Branch, job.PullRequest, ct, mustBeIn: action)
            .ConfigureAwait(false);
        var undo = new WriteJob
        {
            JobId = JobStore.NewId(),
            Time = time.GetUtcNow(),
            Client = Client,
            Tool = job.Tool,
            Step = WriteStep.Undo,
            InstanceId = job.InstanceId,
            Instance = job.Instance,
            Branch = job.Branch,
            PullRequest = job.PullRequest,
            Action = WriteAction.Reopen.Name(),
            Transition = session.Capabilities.TransitionFor(WriteAction.Reopen),
            Rule = job.Rule,
            UndoOf = job.JobId,
            Findings = results,
        };
        jobs.Save(undo);
        jobs.MarkUndone(job.JobId, undo.JobId);
        audit.Append(new AuditRecord
        {
            Time = undo.Time,
            Client = Client,
            Tool = job.Tool,
            Instance = job.Instance,
            Project = string.Join(",", undo.Projects),
            DurationMs = (long)time.GetElapsedTime(started).TotalMilliseconds,
            Outcome = AuditOutcome.Ok,
            Result = $"undo of {job.JobId}: {undo.Done} done, {undo.Skipped} skipped, {undo.Failed} failed",
            IsWrite = true,
            Findings = undo.Findings.Count,
            Step = WriteStep.Undo,
            JobId = undo.JobId,
            Done = undo.Done,
            Skipped = undo.Skipped,
            Failed = undo.Failed,
        });
        return undo;
    }

    /// <summary>Used for the dry run: the engine only reads.</summary>
    private sealed class NoWrites : ISonarWriter
    {
        public static readonly NoWrites Instance = new();

        public Task AddCommentAsync(string issueKey, string text, CancellationToken ct) => throw new InvalidOperationException("dry run");

        public Task DoTransitionAsync(string issueKey, string transition, CancellationToken ct) => throw new InvalidOperationException("dry run");

        public Task<BulkChangeResult> BulkChangeAsync(IReadOnlyList<string> issueKeys, string? transition, string? comment, CancellationToken ct) =>
            throw new InvalidOperationException("dry run");
    }
}
