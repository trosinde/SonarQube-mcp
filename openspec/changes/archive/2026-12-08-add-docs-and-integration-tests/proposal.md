# Proposal

## Why

Unit and contract tests run against an in-memory fake and recorded answers. They cannot show whether the
real `sonar-mcp` process works over stdio as Claude Code drives it, whether the version-dependent requests
are accepted by real servers, and how errors (expired token, rate limit, timeouts) reach the AI. Users also
need a manual beyond the README.

## What Changes

- `tests/SonarSimulator`: ASP.NET Minimal API simulating the SonarQube Web API in the variants the server
  must handle (version, edition, token rights, expired token, 10,000 limit) with faults on demand.
- `tests/SonarMcp.IntegrationTests`: starts the real `sonar-mcp` process (CLI and `--stdio`) and drives
  every tool against the simulator; the same path against a real SonarQube when configured.
- `integration.yml`: nightly against SonarQube Community Build and 9.9 LTA in containers with an analysed
  test project (`tests/integration-project`, `build/integration/prepare-sonarqube.sh`).
- `ci.yml`: the simulator tests run on every push (Windows and Linux).
- `docs/manual/`: user manual skeleton (installation, instances, tools, permissions, versions, troubleshooting).
- Fixes found by these tests: the file facet needs a project filter (real servers answer 400 without);
  `sonar_findings_by_rule` counted a file once per rule in its summary; the overview note on impacts in two
  categories appeared for legacy servers.

## Capabilities

### New Capabilities
- `integration-testing`: simulator, end-to-end tests over stdio, nightly test against real SonarQube.
- `user-manual`: the manual and what it covers.

### Modified Capabilities
- `finding-access`: new requirement "File counts" (distinct files; file facet needs a project filter).
- `project-overview`: new requirement "Impact note" (only for the MQR model).

## Impact

- New projects `tests/SonarSimulator` (framework reference `Microsoft.AspNetCore.App`, no NuGet package) and
  `tests/SonarMcp.IntegrationTests` (xunit.v3 as already used).
- `src/SonarMcp.Core/Tools/FindingTools.cs`, `OverviewTools.cs`, the 401 message in `SonarHttp.cs`.
- Workflows `ci.yml` (extra step) and `integration.yml` (new).
