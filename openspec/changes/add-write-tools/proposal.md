# Proposal

## Why

Phase 1 lets the AI judge findings but not record the verdict: users still have to open SonarQube and set
"Accepted" or "False positive" on every finding by hand, often dozens of the same rule. Phase 2 of the concept
lets the AI comment and change the status of findings, single and in bulk, without losing control: nothing is
written before the user has seen exactly what will change.

## What Changes

- Two write tools in group Comments and Status: `sonar_comment` (comment) and `sonar_set_status`
  (`accept`, `false_positive`, `reopen`, always with a comment). Selection by `findingKey`, `findingKeys` or a
  filter like `sonar_analyze_rule` (`ruleKey`, `projects`, `severity`, `category`, `branch` / `pullRequest`).
- **Dry run first**: for more than one finding `dryRun` defaults to true. A dry run only reads and returns
  count, projects, severities, the first 10 findings and a `previewId`. Executing takes only the `previewId`
  and changes exactly the findings of that preview with its action and comment. A single finding runs
  directly.
- Guardrails: at most 1000 findings per job (setting), overwrite protection per finding (`updateDate` read in
  the dry run), comment prefix «[AI-assisted review]», transition names checked against the instance
  (`accept` from 10.4, `wontfix` before), `bulk_change` in packages of at most 500, result per finding
  (done, skipped, failed) and a job ID.
- Groups Comments and Status default to Blocked: writing is switched on actively per group, instance or
  project with Allowed or Ask, like every other tool. Effective rights per project (Read = Browse, Write =
  Administer Issues) are checked by the connection test and restrict the write tools.
- Approval window for writes shows action, count, projects, rule, preview state, the comment text and the
  first 10 findings; the Allow button names action and count.
- Log: dry runs, jobs and their results; job details per finding; "Undo" of a status job (reopen) from the
  Manager after a confirmation.
- `ReadOnlyGuardTests` becomes a write guard: writing endpoints and non-GET verbs only in the write code.
- Simulator accepts and remembers writes; end-to-end tests over stdio write against it.
- Manager pages per the Phase 2 page of the UI proposal (Tools & permissions, approval window, Log);
  manual chapter on writing.

## Capabilities

### New Capabilities
- `finding-write`: the write tools, dry run and preview, execution, limits, overwrite protection, transitions,
  results and job records.
- `write-rights`: effective Read/Write rights from the connection test and how they
  restrict the write tools, shown on "Tools & permissions".

### Modified Capabilities
- `tool-permissions`: groups Comments and Status are active (no longer "Phase 2"), with their tools.
- `approval-flow`: approval requests for writes carry action, count, preview, comment text and first 10
  findings; title format for writes.
- `audit-log`: records for dry runs and write jobs with job ID and counts; job details and Undo in the log.
- `caching`: requirement "Read only" becomes a write guard limited to the write code.
- `integration-testing`: the simulator accepts and remembers writes; end-to-end write tests.

## Impact

- Core: new `Tools/WriteTools.cs`, `Sonar/SonarWriter.cs` (the only POST code), `Writes/` (previews, jobs),
  `ApprovalRequest` and `AuditRecord` fields, `ConnectionTester` rights check, `Instance.ProjectRights`,
  `ServerSettings.MaxWriteFindings` and `PreviewMinutes`.
- Manager.Core / Manager: approval view model and window, permissions tree with rights and effective result,
  log with jobs, job details and Undo.
- Tests: unit and contract tests, simulator POST endpoints, end-to-end write tests; `RealServerTests` write
  only against the throw-away container project.
- Docs: manual chapter "Writing", tools and permissions chapters, README status.
- No new NuGet packages. Data files gain `jobs\` under `%LOCALAPPDATA%\SonarMcpData\` (30 days, no comment
  texts, no code).
