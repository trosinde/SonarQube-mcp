# Proposal

## Why

AI agents need SonarQube findings per project – first as numbers, then single findings with code – without
iterating over projects themselves and without loading more data than needed. The official SonarQube MCP
server needs Docker and has a source-available licence; this server follows the stack and deployment of the
other own MCP servers (AzDO MCP): one self-contained `sonar-mcp.exe` over stdio, tokens protected with DPAPI,
permissions per tool and project.

## What Changes

- New .NET 10 solution `SonarMcp.sln` with `src/SonarMcp.Core`, `src/SonarMcp.Server` (`sonar-mcp.exe`) and `tests/SonarMcp.Tests`.
- MCP server over stdio with a tool catalogue, filtered tool list and `notifications/tools/list_changed`.
- SonarQube instances in `instances.json` (no secrets), tokens DPAPI-encrypted under `secrets\`, CLI `sonar-mcp instance …` to set them up until the Manager exists.
- Detection of version and edition per instance; unified severity/category model.
- Permission model of AzDO MCP (Allowed / Ask / Blocked on Group, Tool, Instance, Project), approval flow over a named pipe, audit log.

## Capabilities

### New Capabilities
- `mcp-adapter`: stdio protocol handling, tool listing, instance selection, error reporting.
- `sonar-connection`: instances, token storage, version/edition detection, severity model.
- `tool-permissions`: modes, levels, defaults, visibility, filtered tool list.
- `approval-flow`: Ask mode, approval over the Manager pipe, pause.
- `audit-log`: per-call records, retention, export.

### Modified Capabilities
- none

## Impact

- New code: `src/SonarMcp.Core`, `src/SonarMcp.Server`, `tests/SonarMcp.Tests`.
- Dependencies as in AzDO MCP: `ModelContextProtocol` (Server), `System.Security.Cryptography.ProtectedData` (Core), xUnit v3 (tests).
