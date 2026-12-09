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
dotnet run --project tests/SonarMcp.Tests              # unit and contract tests
dotnet run --project tests/SonarMcp.IntegrationTests   # sonar-mcp over stdio against the simulator
```

The tests run on Linux and Windows. Test stages (see concept, “Entwicklung und Test ohne Firmeninstanz”):

1. **Unit** – `FakeSonar` in memory behind `ISonarClient`: matrix, grouping, paging, budget, permissions.
2. **Contract** – `SonarClientContractTests` read the response examples in `tests/SonarMcp.Tests/fixtures/`
   (shaped like `api/webservices/response_example`); add anonymised answers from the acceptance test there.
3. **End to end** – `tests/SonarMcp.IntegrationTests` starts the real `sonar-mcp` process (CLI and
   `--stdio`) like Claude Code and drives every tool against `tests/SonarSimulator`. Runs in `ci.yml`.
   With `SONARMCP_IT_URL`, `SONARMCP_IT_TOKEN` and `SONARMCP_IT_PROJECT` set, `RealServerTests` run the
   same path against a real SonarQube – nightly in `integration.yml` against the Community Build and the
   9.9 LTA in containers, with `tests/integration-project` analysed by `build/integration/prepare-sonarqube.sh`.
4. **Real** – manual read-only smoke test against the company instance (the same `RealServerTests`).

### Simulator

`tests/SonarSimulator` is an ASP.NET Minimal API that answers the GET endpoints the server uses, with
sample data (projects SHOP, OPS, LEGACY; optional BULK with many findings). Variants via
`SimulatorOptions`: version (9.9 … 2025.x), edition, tokens (Browse, Administer Issues, no access to OPS,
expired), extra findings for the 10,000 limit, latency. It is strict: parameters the simulated version
does not know are answered with 400, so version-dependent requests are tested. Faults on demand
(`Faults.Enqueue` in process, or `POST /_sim/faults`): 401, 403, 404, 429 with Retry-After, 503, slow
answers, aborted connections. `GET /_sim/requests` lists the requests (without tokens).

```bash
dotnet run --project tests/SonarSimulator -- --port 9000 --version 9.9.8.100196 --edition community
```

Tokens: `sim-browse-token`, `sim-admin-token`, `sim-noaccess-token`, `sim-expired-token` (only valid there).

### Against a SonarQube container locally

```bash
docker run -d --name sq -p 9000:9000 -e SONAR_ES_BOOTSTRAP_CHECKS_DISABLE=true sonarqube:community
GITHUB_ENV=/tmp/it.env build/integration/prepare-sonarqube.sh
set -a; . /tmp/it.env; set +a
dotnet run --project tests/SonarMcp.IntegrationTests -- -class SonarMcp.IntegrationTests.RealServerTests -failSkips
```

## Manual run

```bash
export SONARMCP_DATA=/tmp/sonarmcp-data
export SONARMCP_TOKEN_TEST=<token>          # outside Windows
dotnet run --project src/SonarMcp.Server -- instance add TEST https://sonar.example.local
dotnet run --project src/SonarMcp.Server -- instance test TEST
dotnet run --project src/SonarMcp.Server -- --stdio
```

## Release

Releases are built by `.github/workflows/release.yml` when a tag `v<major>.<minor>.<patch>` (optionally
with a prerelease suffix such as `-rc.1`) is pushed. The workflow runs `build/Build-Release.ps1` on
Windows: build, unit and end-to-end tests, self-contained `win-x64` publish of `sonar-mcp.exe`, signing
with the release certificate (Actions secrets `SIGNING_PFX_BASE64`, `SIGNING_PFX_PASSWORD`), zip and
`SHA256SUMS.txt`. The script refuses any certificate other than `build/signing/SonarMcp.cer`. Tags with a
suffix become prereleases.

```bash
git tag -a v0.1.0-rc.1 -m "SonarQube MCP Manager 0.1.0-rc.1"
git push origin v0.1.0-rc.1
```

Local packaging (Windows): `./build/Build-Release.ps1 -Version 0.1.0-rc.1` (unsigned) or with
`-CertificateThumbprint`.

## Specs

Behaviour is described in `openspec/specs/`. Changes go through `openspec/changes/<name>/` (proposal,
design, tasks, spec deltas) and are archived when done:

```bash
npx @fission-ai/openspec@1.17.0 validate --all --strict
npx @fission-ai/openspec@1.17.0 archive <change> --yes
```
