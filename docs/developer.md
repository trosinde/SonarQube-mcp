# Developer documentation

## Architecture

Each AI session starts its own `sonar-mcp.exe --stdio`. It reads the shared configuration under
`%LOCALAPPDATA%\SonarMcpData\`, talks to SonarQube directly and asks the Manager (named pipe
`SonarMcp-<SID>`, current user only) only for approvals in mode “Ask”. Read tools in mode “Allowed” run
without the Manager.

```
MCP client ──stdio──▶ sonar-mcp.exe ──HTTPS GET──▶ SonarQube
                          │  ▲
              pipe (Ask)  ▼  │ files (instances, permissions, logs, rule cache)
                     SonarQube MCP Manager (later)
```

| Layer | Where | What |
|---|---|---|
| Tools | `Core/Tools` | `ToolCatalog`, one class per area, `ToolExecutor` (instance, permissions, approval, errors, audit) |
| Sessions | `Core/Sonar/SonarSession.cs` | one per instance and process: client, project/matrix/branch caches, rule cache |
| Client | `Core/Sonar/SonarClient.cs` | typed Web API access; translates `IssueQuery` into MQR or legacy parameters |
| HTTP | `Core/Sonar/SonarHttp.cs` | GET only, Basic auth, gzip, 4 parallel, 30 s timeout, one retry on 429/503 |
| Capabilities | `Core/Sonar/ServerCapabilities.cs` | version/edition → severity model, severities, transitions, applications, portfolios |

## Data root

| File | Content |
|---|---|
| `instances.json` | instances, detected version/edition, hidden projects, write switches – no secrets |
| `secrets\<id>.bin` | DPAPI-encrypted token |
| `permissions.json` | modes per group, tool, instance, project |
| `config.json` | optional limits: `matrixCacheMinutes`, `ruleCacheHours`, `maxParallelRequests`, `timeoutSeconds`, `pageBudgetChars`, `maxBranchesPerProject`, `maxRules` |
| `logs\audit-YYYYMMDD.jsonl` | one line per tool call, kept 30 days |
| `cache\rules\<hash>\*.json` | rule descriptions, 24 h |

## Build and test

```bash
dotnet build SonarMcp.sln
dotnet run --project tests/SonarMcp.Tests
```

The tests run on Linux and Windows. Test stages (see concept, “Entwicklung und Test ohne Firmeninstanz”):

1. **Unit** – `FakeSonar` in memory behind `ISonarClient`: matrix, grouping, paging, budget, permissions.
2. **Contract** – `SonarClientContractTests` read the response examples in `tests/SonarMcp.Tests/fixtures/`
   (shaped like `api/webservices/response_example`); add anonymised answers from the acceptance test there.
3. **Integration** – SonarQube Community Build in a container (`integration.yml`, change 3, not yet).
4. **Real** – manual read-only smoke test against the company instance.

## Manual run

```bash
export SONARMCP_DATA=/tmp/sonarmcp-data
export SONARMCP_TOKEN_TEST=<token>          # outside Windows
dotnet run --project src/SonarMcp.Server -- instance add TEST https://sonar.example.local
dotnet run --project src/SonarMcp.Server -- instance test TEST
dotnet run --project src/SonarMcp.Server -- --stdio
```

## Specs

Behaviour is described in `openspec/specs/`. Changes go through `openspec/changes/<name>/` (proposal,
design, tasks, spec deltas) and are archived when done:

```bash
npx @fission-ai/openspec@1.17.0 validate --all --strict
npx @fission-ai/openspec@1.17.0 archive <change> --yes
```
