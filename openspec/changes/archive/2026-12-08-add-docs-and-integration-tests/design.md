# Design

## Simulator instead of more fakes

The end-to-end tests need an HTTP server that behaves like SonarQube where the MCP server depends on it.
A container covers only the Community Build and its current version; commercial editions, old versions,
token variants and faults are not reproducible there. The simulator is an ASP.NET Minimal API in the test
tree (no Docker, no extra package: `Microsoft.AspNetCore.App` is part of the SDK). It starts in process on a
free port, so each test gets its own server and fault queue.

**Strict parameters:** real SonarQube ignores unknown parameters. The simulator answers them with 400 for
the simulated version, so a request with `impactSeverities` against 9.9 or `issueStatuses` against 10.2
fails the test instead of silently returning wrong counts.

**Facet semantics** follow the real server: with an `impactSoftwareQualities` filter the severity filter and
facet only count impacts of those qualities; the file facet needs a project filter. Both were confirmed
against SonarQube 26.12 Community Build.

## End to end over stdio

`McpProcess` starts the built `sonar-mcp` (or `SONARMCP_EXE`) with its own data root and an unused pipe
name, registers the instance through the CLI (token via stdin, DPAPI on Windows; environment variable
elsewhere) and speaks JSON-RPC line by line. Every stdout line must parse as JSON-RPC – a diagnostic on
stdout fails the test.

## Real server

`RealServerTests` use the same driver and are skipped unless `SONARMCP_IT_URL`, `SONARMCP_IT_TOKEN` and
`SONARMCP_IT_PROJECT` are set; in `integration.yml` they run with `-failSkips`. Assertions are generic
(the analysers decide the findings): every tool answers without error, the rule name comes from
`api/rules/show`, the code from `api/sources/lines`, the token appears nowhere. The preparation script
replaces the default admin password, creates a token, analyses a small Python project with the scanner
container and waits for the background task; password and token are masked and never on a command line.

Enterprise endpoints (portfolios, applications) are not used in Phase 1; the simulator gets them with
Phase 3.

## File counts

`sonar_findings_by_rule` adds the file facet to the totals request and counts distinct files there. Without
a project selection the projects are named explicitly when they fit into one request (≤ 50); beyond that
the file counts are left out with a note rather than multiplying requests.
