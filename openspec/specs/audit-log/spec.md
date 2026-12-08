# audit-log Specification

## Purpose
Records every tool call with metadata only, so the user can see what AI clients did.

## Requirements

### Requirement: Audit record per call
Every tool call SHALL be logged with time, client, tool, instance, project(s), duration, number of findings, cache hit and result (OK, error text, denied, blocked, waiting for approval) in one file per day under `logs\`. Records SHALL NOT contain tokens, comment texts or code; finding keys are allowed. Files older than 30 days SHALL be deleted at server start; a CSV export of filtered records SHALL be possible.

#### Scenario: Metadata only
- **WHEN** `sonar_analyze_rule` returned code excerpts
- **THEN** the log holds instance, project and the number of findings, but no code and no token
