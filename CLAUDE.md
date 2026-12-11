# SonarQube MCP Manager

MCP server for SonarQube in .NET 10 plus a WPF tray app (SonarQube MCP Manager) that manages
instances/tokens, tool permissions and approvals. Concept: `docs/konzept/sonarqube-mcp-konzept.md`. Template for structure,
stack, workflows and process: trosinde/AzDO-mcp.

## Hard rules

- No admin rights, no UAC. Never write outside the user profile (`%LOCALAPPDATA%`, `%APPDATA%`, `%USERPROFILE%`, `HKCU`).
- User data lives in `%LOCALAPPDATA%\SonarMcpData\` – never in the program folder
  (`%LOCALAPPDATA%\SonarMcp\` is the installer root and is deleted on uninstall).
- Tokens only DPAPI-encrypted (CurrentUser). Never in plain text on disk, in logs, in tool results, in
  client configs, in tests or in commits. Error texts go through `SecretScrubber`.
- No real tokens, server URLs, names or customer data in code, tests, docs or commits.
  Use placeholders: `https://sonar.example.local`, "Max Muster".
- Phase 1 is read only: GET endpoints only. Writing endpoints (`add_comment`, `do_transition`,
  `bulk_change`) only in the code of `sonar_comment` / `sonar_set_status` (Phase 2); `WriteGuardTests` checks this.
- Data load: counts via facets with `ps=1`; code and rule texts only in `sonar_analyze_rule` / `sonar_get_finding`.
- No new NuGet packages in `SonarMcp.Core`, `SonarMcp.Server`, `SonarMcp.Manager*` without asking the owner. Versions are
  pinned centrally in `Directory.Packages.props`. No GPL/AGPL dependency (`build/check-licenses.py`).
- stdout of `sonar-mcp.exe` belongs to the MCP transport – diagnostics only to stderr.
- Audit log: metadata only (no comment texts, no code). Finding keys are allowed.
- If a rule here conflicts with a spec under `openspec/`: stop and ask.

## Layout

| Path | What |
|---|---|
| `src/SonarMcp.Core` | instances, DPAPI tokens, Web API client, capabilities, caches, tools, permissions, audit log, pipe client (net10.0) |
| `src/SonarMcp.Manager.Core` | Manager logic without WPF: view models, pipe host, project catalog, client setup (net10.0, tested on Linux) |
| `src/SonarMcp.Manager` | WPF tray app `SonarMcp.Manager.exe`: tray, approval windows, pages, themes (net10.0-windows) |
| `src/SonarMcp.Server` | `sonar-mcp.exe --stdio` and `instance` CLI, MCP SDK glue (net10.0) |
| `tests/SonarMcp.Tests` | xUnit v3, runs as an executable; `FakeSonar` (in-memory `ISonarClient`), `fixtures/` (Web API response examples) |
| `tests/SonarSimulator` | ASP.NET Minimal API simulating the SonarQube Web API (versions, editions, tokens, faults) |
| `tests/SonarMcp.IntegrationTests` | the real `sonar-mcp` process over stdio against the simulator; `RealServerTests` against a real SonarQube |
| `tests/integration-project` | small Python project analysed in the SonarQube container (`integration.yml`) |
| `build/` | `Build-Release.ps1` (publish, sign, Velopack, zip, checksums), `Build-Manual.ps1` + `ManualBuilder` (manual PDF), `Test-ReleaseSignatures.ps1`, `coverage-gate.ps1`, licence check, repository setup (`Setup-Repository.ps1`, `Test-RepositorySetup.ps1`, `RepositoryState.ps1`) |
| `tools/Screenshots` | renders the real Manager views with placeholder data for the manual (Windows) |
| `docs/manual/` | user manual (English) |
| `openspec/` | specs and changes (spec-driven); read before changing behaviour |
| `docs/konzept/` | the concept (German) |
| `docs/developer.md` | build, tests, data layout |

## Commands

```bash
dotnet build SonarMcp.slnx
dotnet test --solution SonarMcp.slnx               # all tests (Microsoft.Testing.Platform), Linux and Windows
dotnet test --project tests/SonarMcp.Tests         # unit and contract tests only
npx @fission-ai/openspec@1.17.0 validate --all --strict
python3 build/check-licenses.py SonarMcp.slnx
pwsh ./build/Build-Manual.ps1 -SkipPdf             # manual as HTML -> artifacts/manual
```

Set `SONARMCP_DATA` to a temp folder for manual server runs so the real profile stays untouched.
Outside Windows tokens come from `SONARMCP_TOKEN_<INSTANCE>`.

## Conventions

- C# 14, nullable on, warnings are errors; .NET analyzers `latest-recommended` and code style from `.editorconfig`
  are enforced in the build. Suppress a rule only in `.editorconfig`, with a reason.
- Everything in English: user-facing strings, server messages, docs, code and commits (the concept stays German).
- Small thematic commits, English messages.

## CI and repository

- `ci.yml`: `Build and test (Windows)` (build, all tests with trx and coverage, coverage gate `SonarMcp.Core`, manual
  HTML as artifact `manual-html`), `Core tests (Linux) and licences`, `OpenSpec validate`. The ruleset
  "main protection" requires `Build and test (Windows)` and `OpenSpec validate` – keep these names.
- Repository settings, ruleset and signing secrets: `build/Setup-Repository.ps1` (dry run `-WhatIf`), audit
  `build/Test-RepositorySetup.ps1`, or `/setup-repository` – owner only, in a local session with `gh` and admin
  rights. Cloud sessions cannot set rulesets or secrets.
