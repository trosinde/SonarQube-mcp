# Proposal

## Why

The agent should answer "where are the critical findings, which kinds of defects are they, and are they real?"
with a handful of calls: numbers first, then one rule's findings with code in bulk, single findings only on
demand – with minimal data load on SonarQube and in the AI context.

## What Changes

- Read tools `sonar_overview`, `sonar_list_branches`, `sonar_findings_by_rule`, `sonar_analyze_rule`, `sonar_get_finding`, plus `sonar_list_instances` and `ping`.
- Branch and pull request selection in all read tools.
- Caches: rule texts on disk (shared by all sessions), projects/matrices/branches in memory.

## Capabilities

### New Capabilities
- `project-overview`: matrix per project, totals, branches and pull requests.
- `finding-access`: grouping by rule, bulk analysis with code and size budget, single finding.
- `caching`: rule cache, memory caches, parallelism and retries in use.

### Modified Capabilities
- none

## Impact

- `src/SonarMcp.Core/Tools`, `src/SonarMcp.Core/Sonar`, `src/SonarMcp.Core/Caching`; tests with an in-memory `ISonarClient` fake and Web API response examples under `tests/SonarMcp.Tests/fixtures`.
