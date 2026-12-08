# Design

## Context

Greenfield, modelled on AzDO MCP v2. Runtime is Windows; Core and Server stay testable on Linux (CI), so
Windows-only APIs (DPAPI) sit behind `ISecretProtector`.

## Decisions

**Process split.** Each AI session starts its own `sonar-mcp.exe --stdio` that talks to SonarQube directly.
The Manager (later change) only answers approvals and edits the shared files. Read tools in mode Allowed work
without the Manager.

**Storage** under `%LOCALAPPDATA%\SonarMcpData\` (override `SONARMCP_DATA`): `instances.json` (instances,
detected version/edition, hidden projects, write switches – no secrets), `secrets\<instance-id>.bin` (DPAPI,
CurrentUser, app entropy), `permissions.json`, `config.json` (limits, optional), `logs\audit-YYYYMMDD.jsonl`,
`cache\rules\`. Writes are atomic (temp + move) under named mutexes; readers re-read on mtime/size change.

**Tokens outside Windows.** Where DPAPI does not exist, nothing is stored; the token comes from
`SONARMCP_TOKEN_<INSTANCE>` (integration tests in a container). On Windows the variable is only a fallback.

**Auth.** Basic auth with the user token as user name works on all supported versions (Bearer only from 10.0).

**Capabilities.** `api/server/version` and `api/navigation/global` (edition) at first use per process and in
`sonar-mcp instance test`; stored in `instances.json`, which makes running servers re-check their tool list.
Version ≥ 10.2 → impacts model (`mqr`), ≥ 10.8 adds BLOCKER/INFO, ≥ 10.4 `issueStatuses` and `accept`.
New version schemes (2025.x, Community Build 25.x) compare numerically and count as newer than 10.8.

**Permissions per project inside a call.** Tools that span projects resolve the selection first, then the
executor evaluates the mode per project: Blocked projects drop out and are named, Ask projects need one approval
for the whole call. A tool blocked on tool/group/instance level without any project override is refused before
any request is sent.

## Risks

- Phase 1 has no Manager UI: instances are set up with the CLI. Accepted until `add-tray-manager`.
