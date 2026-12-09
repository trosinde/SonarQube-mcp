## MODIFIED Requirements

### Requirement: Audit record per call
Every tool call SHALL be logged with time, client, tool, instance, project(s), duration, number of findings, cache hit and result (OK, error text, denied, blocked, waiting for approval) in one file per day under `logs\`. Calls of the write tools SHALL additionally record the step (dry run, execute, undo), the preview ID, the job ID and the numbers of findings done, skipped and failed. Records SHALL NOT contain tokens, comment texts or code; finding keys are allowed. Files older than 30 days SHALL be deleted at server start; a CSV export of filtered records SHALL be possible.

#### Scenario: Metadata only
- **WHEN** `sonar_analyze_rule` returned code excerpts
- **THEN** the log holds instance, project and the number of findings, but no code and no token

#### Scenario: Write job
- **WHEN** a preview of 19 findings was executed and 2 were skipped
- **THEN** the record holds step "execute", the preview ID, the job ID, 17 done, 2 skipped and 0 failed, but not the comment

## ADDED Requirements

### Requirement: Write jobs in the log
The Log page SHALL offer a filter "Write jobs and previews" and SHALL show for a selected job its preview, approval, requests and the result per finding with the reason for skipped or failed ones.

#### Scenario: Job details
- **WHEN** the user selects a job with 2 skipped findings
- **THEN** the details list both keys with their reason

### Requirement: Undo of a status job
For a status job with done findings the Log SHALL offer "Undo – reopen <n> …". After a confirmation naming the count, the Manager SHALL reopen the findings the job changed that still have the status it set, with the comment «[AI-assisted review] Undo of job <jobId>», as a new job with step "undo" and client "SonarQube MCP Manager". An undone job SHALL show "undone"; comment jobs SHALL have no Undo.

#### Scenario: Undo
- **WHEN** job j-0419 accepted 17 findings and the user confirms "Undo – reopen 17"
- **THEN** the 17 findings are reopened, a new job with step "undo" is logged and j-0419 shows "undone"

