# integration-testing Specification

## Purpose
Proves that the real sonar-mcp process works end to end over stdio against every SonarQube variant it supports – simulated on every push, real servers nightly.

## Requirements

### Requirement: SonarQube simulator
The repository SHALL contain a simulator of the SonarQube Web API (`tests/SonarSimulator`) that serves the GET endpoints the server uses with fixed sample data, without Docker. It SHALL be configurable in version, edition, token rights (Browse, Administer Issues, no access to a project, expired) and number of findings, and SHALL reject parameters the simulated version does not know with 400.

#### Scenario: Old version
- **WHEN** the simulator runs as 9.9 and a request contains `issueStatuses`
- **THEN** it answers 400 naming the unknown parameter

### Requirement: Faults on demand
The simulator SHALL inject faults for the next requests to a path on demand: 401, 403, 404, 429 and 503 with Retry-After, slow answers and aborted connections. It SHALL log every request without the token.

#### Scenario: Rate limit
- **WHEN** one 429 with Retry-After 1 is queued for `api/rules/show`
- **THEN** `sonar_analyze_rule` succeeds after one retry and the log shows two rule requests

### Requirement: End-to-end tests over stdio
The end-to-end tests SHALL start the real `sonar-mcp` process with its own data root, set up the instance through the CLI and call every tool over stdio like an MCP client. Every line on stdout SHALL be JSON-RPC. They SHALL cover at least the versions 9.9, 10.4, 10.8 and 2025.x, an expired token, a project without access, rate limit, unavailability, timeout, aborted connection and the 10,000 limit, and SHALL run on every push.

#### Scenario: Token never leaks
- **WHEN** a tool fails because the token expired
- **THEN** the result names 401 and neither the result, stderr nor the audit log contains the token

### Requirement: Test against real SonarQube
The same end-to-end path SHALL run nightly and on demand against SonarQube Community Build and the 9.9 LTA in containers with an analysed test project. Without a configured server these tests SHALL be skipped locally and SHALL fail in the nightly workflow.

#### Scenario: Nightly
- **WHEN** `integration.yml` runs
- **THEN** the container is prepared with a random admin password and a masked token, the test project is analysed and every tool answers without error
