## Context

Reference for every file: trosinde/intranet_scrapper-mcp and trosinde/outlook-mcp (state 2026-12-11), identical in
frame; the same alignment runs for AzDO MCP and Polarion MCP. SonarQube MCP already has the ruleset
"main protection", the signing secrets, `build/signing/SonarMcp.cer` (thumbprint in `SECURITY.md`), the Linux job,
`build/check-licenses.py`, `build/Build-Manual.ps1` and `build/ManualBuilder`.

GitHub state read on 2026-12-11 differs from the family's desired state in three points: squash commit title and
message (`COMMIT_OR_PR_TITLE` / `COMMIT_MESSAGES` instead of `PR_TITLE` / `PR_BODY`), required checks not bound to
the GitHub Actions app and `strict_required_status_checks_policy` false instead of true. Actions settings could not
be read from the cloud session.

## Decisions

### S1 Copy, then adapt names
Copy `global.json`, `.editorconfig`, `.gitattributes`, `build/coverage-gate.ps1`, `build/RepositoryState.ps1`,
`build/Setup-Repository.ps1`, `build/Test-RepositorySetup.ps1` and `.claude/commands/setup-repository.md` from
Intranet MCP and replace product names. No new logic. `Directory.Build.props` keeps the SonarQube specifics
(`TargetFramework` net10.0, `InvariantGlobalization` false).

### S2 Analyzer findings in their own commit
Findings from `latest-recommended` and code style enforcement are fixed in one separate commit without behaviour
change. A needed suppression goes into `.editorconfig` with a reason.

### S3 Coverage gate on SonarMcp.Core, measured first
Core line coverage is measured in CI before the gate is switched on. If it is at least 80 %, the gate is 80 %. If it
is lower, the gate starts at the measured value rounded down and the owner decides in the review whether to add
tests and raise it. Only `SonarMcp.Tests` contributes (the end-to-end tests run the server as a separate process).

### S4 End-to-end tests stay in both jobs
The simulator end-to-end tests (`tests/SonarMcp.IntegrationTests`) keep running on Windows and Linux; with
Microsoft.Testing.Platform they run through `dotnet test --solution`. `RealServerTests` skip without a server, as
today; `integration.yml` keeps its own invocation with `-failSkips`.

### S5 Repository setup reuses the certificate
The new `Setup-Repository.ps1` builds a certificate in memory on any system (like Intranet MCP) only when the
secrets are missing; with both secrets and a valid `build/signing/SonarMcp.cer` it prints
`Signing certificate: reused <thumbprint>` and changes nothing. Applying and auditing needs the owner's `gh` with
admin rights in a local session; the first run is expected to change the three points listed under Context.

## Risks / Trade-offs

- Many analyzer findings → separate commit, suppressions only with reason.
- `.slnx` needs SDK ≥ 9.0.200 → SDK 10.0.403 pinned in `global.json`.
- No .NET SDK in the cloud session → every build result comes from GitHub Actions on the branch.
