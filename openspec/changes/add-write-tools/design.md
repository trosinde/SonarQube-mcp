# Design

## Context

Phase 1 already prepared the frame: `ToolGroup.Comments` / `Status` (default Ask in Phase 1, Blocked from this change on), `ToolDefinition.IsWrite`,
`Instance.WriteEnabledProjects` with `AllowsWrite`, the evaluator's `WriteDisabled` block, `AuditRecord.IsWrite`
and transitions in `SonarIssue`. The HTTP layer (`SonarHttp`) has only GET, and `ReadOnlyGuardTests` forbids any
writing call in `src/`. Each AI client starts its own `sonar-mcp` process; the Manager talks to them over the
named pipe. The UI target is the Phase 2 page of the UI proposal (P2-1 to P2-5).

## Goals / Non-Goals

**Goals:**
- Nothing is written to SonarQube before the user has seen exactly what changes (dry run, preview, approval).
- One code path for all writes, guarded by a test.
- Bulk writes stay cheap: one `bulk_change` per 500 findings, GET checks before and after.

**Non-Goals:**
- Writing anything other than comments and the three status transitions (no assign, no tags, no severity).
- Sharing previews between processes or clients.
- Undo of comments (SonarQube cannot remove them for the AI's user without admin rights; out of scope).

## Decisions

**One writer class.** `Sonar/SonarWriter.cs` is the only code with POST: `AddCommentAsync`, `DoTransitionAsync`,
`BulkChangeAsync` (form-encoded, 500 keys max, `sendNotifications=false`). It reuses `SonarHttp`'s auth,
timeout, the 4-request limit and one retry on 429/503 – but no retry on a timeout of a POST, to avoid writing
twice. `ReadOnlyGuardTests` allows the writing words only in `SonarWriter.cs` and forbids `api/issues/set_`
everywhere. The tools (`Tools/WriteTools.cs`) and the Manager's Undo both go through it; CLAUDE.md's rule
"writing only in the code of `sonar_comment` / `sonar_set_status`" is read as "only in the writer those tools
use" – the Undo reuses that writer and adds no write code.

**Preview store in the process.** `Writes/PreviewStore` keeps previews in memory with an ID `p-` + 8 hex
characters, the tool, action, comment, instance, branch, the findings (key, project, file, line, severity,
status, transitions, `updateDate`) and the expiry (`PreviewMinutes`, default 15). A preview is removed when
executed or expired. Each client has its own process, so a preview is bound to the client that made it without
extra checks. The comment text lives only here and in the approval request.

**Selection.** `findingKeys` and a single `findingKey` are read with `issues/search?issues=…` (500 per page);
the filter reuses the query building of `sonar_analyze_rule` (`FindingQuery`) with `additionalFields=transitions`
and no code or rule text. Counting first with `ps=1` gives the total for the limit check before paging.

**Execute.** Read the preview's keys again (`issues=…`), skip changed `updateDate` and missing findings, skip
findings without the needed transition, write the rest (`bulk_change` per 500, or `add_comment` +
`do_transition` for one), read again and classify done (target status or comment present), skipped, failed.
The transition name comes from `ServerCapabilities` (`accept` ≥ 10.4, else `wontfix`).

**Permissions per project in a write.** `AuthorizeAsync` stays the single gate. For write tools it runs when the
write is executed (a dry run of a write tool is a read and is not asked, but still refused when the tool is
Blocked for all its projects). Comments and Status default to Blocked, so writing needs an explicit Allowed or
Ask on a group, instance or project – the same three modes as every other tool, no separate switch. The effective rights (`Instance.ProjectRights`) join the evaluator: Read `no`
blocks everything, Write `no` blocks group Status only.

**Approval request.** `ApprovalRequest` gets optional `Write` details: `Action`, `PreviewId`, `PreviewAt`,
`ChangedSince`, `Branch`, `Rule`, `Comment`, `First` (≤ 10 findings). The Manager shows them in the approval
window (P2-3); the title follows `approval-flow`. Phase 1 requests stay as they are.

**Rights check.** `ConnectionTester` adds one `issues/search?componentKeys=<p>&ps=1&additionalFields=transitions`
per project (4 in parallel) and stores `ProjectRights { Read, Write, CheckedAt }` per project in `instances.json`.
New projects inherit the mode of their instance or group, so writing stays Blocked until it is switched on.

**Jobs and Undo.** `Writes/JobStore` writes `jobs\<jobId>.json` (atomic, mutex like the other files): keys,
result, status before, action, preview ID, client – no comment text. Undo in the Manager reads the job, makes its
own dry run (keys still in the status the job set), shows a confirmation with the count and writes the reopen
through `SonarWriter` with the Manager's session; the job gets `UndoneBy`.

**Settings.** `ServerSettings.MaxWriteFindings` (1000) and `PreviewMinutes` (15) in `config.json`; the Manager
edits `MaxWriteFindings` on "Tools & permissions".

**Answer shape.** Like the read tools: one summary line, then compact JSON. Dry run: `dryRun`, `previewId`,
`validUntil`, `action`, `transition`, `instance`, `branch`, `count`, `limit`, `projects`, `bySeverity`, `first`,
`mode`, `alreadyInTargetStatus`.

## Risks / Trade-offs

- `bulk_change` reports only totals → the read after writing costs one GET per 500 keys; accepted for exact
  per-finding results.
- A finding can change between the second read and the write (milliseconds); SonarQube has no conditional write.
  Accepted; the window is small and the job file records the status before.
- Previews die with the process (client restart) → the AI simply makes a new dry run.
- Undo cannot restore a comment or a status changed by someone else after the job; it only reopens findings that
  still have the status the job set.
