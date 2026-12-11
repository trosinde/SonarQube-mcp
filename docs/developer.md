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
                     SonarQube MCP Manager (tray, WPF)
```

| Layer | Where | What |
|---|---|---|
| Tools | `Core/Tools` | `ToolCatalog`, one class per area, `ToolExecutor` (instance, permissions, approval, errors, audit) |
| Sessions | `Core/Sonar/SonarSession.cs` | one per instance and process: client, project/matrix/branch caches, rule cache |
| Client | `Core/Sonar/SonarClient.cs` | typed Web API access; translates `IssueQuery` into MQR or legacy parameters |
| HTTP | `Core/Sonar/SonarHttp.cs` | GET only, Basic auth, gzip, 4 parallel, 30 s timeout, one retry on 429/503 |
| Instances | `Core/Instances` | DPAPI token store, `ConnectionTester` (CLI `instance test` and Manager), token traffic light |
| Capabilities | `Core/Sonar/ServerCapabilities.cs` | version/edition → severity model, severities, transitions, applications, portfolios |
| Manager logic | `Manager.Core` (net10.0) | view models, pipe host (`ManagerHost`), project catalog (facet counts), client setup, autostart, reminders – unit tested on Linux |
| Manager UI | `Manager` (WPF, net10.0-windows) | tray icon and menu, approval windows, pages, light/dark colours; no logic beyond binding |

The WPF project builds on Linux (`EnableWindowsTargeting`) but runs only on Windows. Bindings are not
checked at build time, so keep logic in `Manager.Core` and test it there. Tokens never pass through a
binding: the `PasswordBox` hands them to the view model in code-behind.

## Data root

| File | Content |
|---|---|
| `instances.json` | instances, detected version/edition, hidden projects, token rights per project – no secrets |
| `secrets\<id>.bin` | DPAPI-encrypted token |
| `permissions.json` | modes per group, tool, instance, project |
| `config.json` | optional limits: `matrixCacheMinutes`, `ruleCacheHours`, `maxParallelRequests`, `timeoutSeconds`, `pageBudgetChars`, `maxBranchesPerProject`, `maxRules` |
| `reminders.json` | last day a token reminder was shown, per instance (Manager) |
| `logs\audit-YYYYMMDD.jsonl` | one line per tool call, kept 30 days |
| `cache\rules\<hash>\*.json` | rule descriptions, 24 h |

## Build and test

```bash
dotnet build SonarMcp.slnx
dotnet test --solution SonarMcp.slnx                   # all tests through Microsoft.Testing.Platform
dotnet test --project tests/SonarMcp.Tests             # unit and contract tests
dotnet test --project tests/SonarMcp.IntegrationTests  # sonar-mcp over stdio against the simulator
```

The SDK and the test runner are pinned in `global.json` (SDK 10.0.403, Microsoft.Testing.Platform). The test
projects are executables, so `dotnet run --project tests/SonarMcp.Tests` with xUnit options still works.
CI measures the line coverage of `SonarMcp.Core` and fails below the minimum in `ci.yml`
(`build/coverage-gate.ps1`); locally:

```bash
dotnet test --solution SonarMcp.slnx --coverage --coverage-output-format cobertura --results-directory TestResults
pwsh ./build/coverage-gate.ps1 -Results TestResults -Package SonarMcp.Core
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

`release.yml` runs on a tag `v*.*.*` (or by hand with an existing tag) on a Windows runner and calls
`build/Build-Release.ps1`, the same script you can run locally on Windows:

1. restore, build, unit tests
2. `dotnet publish` of `sonar-mcp.exe` and `SonarMcp.Manager.exe` self-contained (win-x64) into one folder
3. the manual as PDF (`build/Build-Manual.ps1`: `build/ManualBuilder` joins `docs/manual/README.md` and the
   chapters it links into one HTML, headless Edge prints it)
4. signing with signtool (certificate from the secrets `SIGNING_PFX_BASE64` / `SIGNING_PFX_PASSWORD`, imported
   for the build only), then `vpk pack` (per-user setup, update files) and the portable zip
5. `build/Test-ReleaseSignatures.ps1` checks the setup and every EXE in the full package and the zip
6. `SHA256SUMS.txt`, then the GitHub release with all files

A regular release without certificate fails; a prerelease (`v1.0.0-rc.1`) may be unsigned.
`signing-test.yml` checks the signing path on every PR that touches it, with a throwaway certificate and
three tampered copies that must fail. Velopack's packer `vpk` is a local tool (`dotnet-tools.json`).

```powershell
./build/Build-Release.ps1 -Version 1.0.0-rc.1                  # unsigned, local test
./build/Build-Manual.ps1 -SkipPdf                               # manual as HTML (any OS)
```

### Screenshots

`tools/Screenshots` renders the real WPF views with placeholder data (`Fixture.cs`, the in-memory `FakeSonar`)
to `docs/manual/images/*.png` and `docs/assets/*.png`. `screenshots.yml` runs it on a Windows runner for every
PR that touches the Manager and uploads the pictures as artifact; commit them from there when the UI changed.

## Repository setup

The GitHub settings, the ruleset "main protection" (required checks `Build and test (Windows)` and
`OpenSpec validate`) and the signing secrets are kept as code, like in the other MCP servers:

```powershell
pwsh ./build/Setup-Repository.ps1 -WhatIf   # dry run: what would change
pwsh ./build/Setup-Repository.ps1           # apply, then audit
pwsh ./build/Test-RepositorySetup.ps1       # read-only audit: OK / DIFF per setting
```

The desired state is in `build/RepositoryState.ps1`. Applying needs the owner's `gh` login with admin rights, so it
runs only in a local session (Claude Code command `/setup-repository`). The existing certificate
`CN=SonarQube MCP Manager` (`build/signing/SonarMcp.cer`) is reused while it is valid; `-RenewCertificate` creates a
new one.

## Specs

Behaviour is described in `openspec/specs/`. Changes go through `openspec/changes/<name>/` (proposal,
design, tasks, spec deltas) and are archived when done:

```bash
npx @fission-ai/openspec@1.17.0 validate --all --strict
npx @fission-ai/openspec@1.17.0 archive <change> --yes
```
