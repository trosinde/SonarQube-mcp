## ADDED Requirements

### Requirement: Write tools
The server SHALL offer `sonar_comment` (group Comments, requires `text`) and `sonar_set_status` (group Status, requires `action` – `accept`, `false_positive` or `reopen` – and `comment`). Every stored comment SHALL start with «[AI-assisted review] ».

#### Scenario: Status without comment
- **WHEN** `sonar_set_status` is called with `action=accept` and no `comment`
- **THEN** the call fails with "Parameter “comment” is missing." before any request

### Requirement: Selection of findings
Both write tools SHALL take exactly one selection: `findingKey` (one finding), `findingKeys` (list) or a filter with `ruleKey` and optionally `projects`, `severity`, `category`, `branch` or `pullRequest`, resolved like `sonar_analyze_rule` (open findings only; for `action=reopen` the accepted and false-positive findings). No or more than one selection SHALL be refused before any request.

#### Scenario: Two selections
- **WHEN** `sonar_set_status` is called with `findingKey` and `ruleKey`
- **THEN** the call fails with "Give exactly one of findingKey, findingKeys or ruleKey." and nothing is sent to SonarQube

### Requirement: Dry run and preview
For a selection of more than one finding `dryRun` SHALL default to true. A dry run SHALL send GET requests only and SHALL return a `previewId`, valid for `PreviewMinutes` (default 15). The answer SHALL start with "Preview <previewId> · nothing changed."

#### Scenario: Bulk without previewId
- **WHEN** `sonar_set_status` is called with `ruleKey=python:S5332`, `projects=["SHOP"]`, `action=accept` and a comment, and the filter matches 23 open findings
- **THEN** the answer starts "Preview p-… · nothing changed.", names 23 findings in SHOP and lists 10 of them, and SonarQube received only GET requests

### Requirement: Preview content
A dry run SHALL return the action, the count, the projects with counts, the counts per severity, the first 10 findings (key, file, line, severity, status), the effective mode of the tool and how many findings already have the target status.

#### Scenario: Mode shown
- **WHEN** Status is "Ask" and a dry run of `sonar_set_status` runs
- **THEN** its answer contains `"mode": "Ask"`

### Requirement: Preview scope
A preview SHALL be kept in the memory of the server process that made it; another process SHALL not know it. A single finding (`findingKey`) SHALL run without preview unless `dryRun=true` is given.

#### Scenario: Single finding
- **WHEN** `sonar_comment` is called with one `findingKey` and a text in mode "Allowed"
- **THEN** the comment is written at once and the answer names the finding and a job ID

### Requirement: Execute a preview
A call with `previewId` SHALL execute exactly the findings of that preview with the preview's tool, action and comment; it SHALL NOT re-run the filter or add findings. Any selection, `action`, `text` or `comment` given together with `previewId` SHALL be refused. A preview SHALL be executed at most once. An unknown or expired preview SHALL be refused with "Preview <id> unknown or expired – make a new dry run." A preview made by the other write tool SHALL be refused.

#### Scenario: Expired preview
- **WHEN** a preview is executed 16 minutes after its dry run with the default validity of 15 minutes
- **THEN** the call fails with "Preview p-… unknown or expired – make a new dry run." and nothing is written

#### Scenario: Preview used twice
- **WHEN** a preview was executed and the same `previewId` is sent again
- **THEN** the call fails as unknown or expired

### Requirement: Limit per job
A job SHALL contain at most `MaxWriteFindings` findings (default 1000, setting in `config.json`). A dry run that matches more SHALL fail with the count and the limit and SHALL return no `previewId`.

#### Scenario: Too many
- **WHEN** a filter matches 1,240 findings with the default limit
- **THEN** the dry run fails with "1240 findings match – more than the limit of 1000 per job. Narrow the filter (projects, severity, branch)."

### Requirement: Overwrite protection
The preview SHALL keep each finding's `updateDate` as read in the dry run. Before writing, the server SHALL read the findings again and SHALL skip every finding whose `updateDate` changed or that is no longer found, reporting it as skipped with "changed since the dry run" or "not found". A single finding without preview SHALL be written without this check.

#### Scenario: Changed meanwhile
- **WHEN** one of 19 previewed findings got a comment in SonarQube after the dry run
- **THEN** 18 are written and the answer reports 1 skipped with "changed since the dry run"

### Requirement: Transitions
`accept` SHALL use the transition `accept` on SonarQube 10.4 and newer and `wontfix` before; `false_positive` SHALL use `falsepositive`; `reopen` SHALL use `reopen`. A finding whose transitions (read again before writing) do not contain the needed one SHALL be skipped with "transition not allowed".

#### Scenario: Old server
- **WHEN** `sonar_set_status` with `action=accept` runs against SonarQube 9.9
- **THEN** the request uses `do_transition=wontfix`

### Requirement: Write requests
Several findings SHALL be written with `api/issues/bulk_change` (comment and transition in one request, `sendNotifications=false`) in packages of at most 500 keys; one finding with `api/issues/add_comment` and, for a status, `api/issues/do_transition`. After writing, the server SHALL read the findings once more and report each as done, skipped or failed.

#### Scenario: Large job
- **WHEN** a preview of 740 findings is executed
- **THEN** two `bulk_change` requests are sent, with 500 and 240 keys

### Requirement: Write result
The answer of a write SHALL start with one line "<action> <n> findings in <projects>: <done> done, <skipped> skipped, <failed> failed (job <jobId>)" followed by compact JSON with the findings per result and the reason for every skipped or failed one.

#### Scenario: Result line
- **WHEN** 17 of 19 findings were accepted in SHOP and 2 skipped
- **THEN** the answer starts "accept 19 findings in SHOP: 17 done, 2 skipped, 0 failed (job j-…)"

### Requirement: Job record
Each job SHALL be stored as `jobs\<jobId>.json` under the data root with time, client, tool, instance, branch, action, preview ID, finding keys with their result and the status before the job, but SHALL NOT contain the comment text or code. Job files older than 30 days SHALL be deleted at server start.

#### Scenario: Job file without comment
- **WHEN** a job with the comment «[AI-assisted review] internal endpoint» was executed
- **THEN** `jobs\<jobId>.json` lists the keys and results but not the comment text

