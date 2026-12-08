# Tasks

## 1. Simulator
- [x] 1.1 `tests/SonarSimulator` with the GET endpoints used by the server and sample data
- [x] 1.2 Variants: version, edition, token profiles, bulk findings, latency, strict parameters
- [x] 1.3 Faults on demand (401, 403, 404, 429, 503, slow, abort), request log, standalone start

## 2. End-to-end tests
- [x] 2.1 `McpProcess`: CLI and stdio driver with own data root
- [x] 2.2 All tools against 10.8 Enterprise, 10.4 Developer, 9.9 Community, 2025.1
- [x] 2.3 Expired token, no access, rate limit, unavailability, timeout, aborted connection, 10,000 limit
- [x] 2.4 `RealServerTests` against a configured SonarQube

## 3. Workflows
- [x] 3.1 `integration.yml` with Community Build and 9.9 LTA containers, `prepare-sonarqube.sh`, `tests/integration-project`
- [x] 3.2 Simulator tests in `ci.yml` (Windows and Linux)
- [x] 3.3 Preparation and `RealServerTests` run locally against SonarQube 26.12 and 9.9 containers

## 4. Fixes found by the tests
- [x] 4.1 File facet only with project filter; note beyond 50 projects
- [x] 4.2 Distinct file count in the summary of `sonar_findings_by_rule`
- [x] 4.3 Impact note in `sonar_overview` only for MQR
- [x] 4.4 `FakeSonar` rejects the file facet without project filter like the real server

## 5. Documentation
- [x] 5.1 `docs/manual/` (installation, instances, tools, permissions, versions, troubleshooting)
- [x] 5.2 README, developer documentation, CLAUDE.md
