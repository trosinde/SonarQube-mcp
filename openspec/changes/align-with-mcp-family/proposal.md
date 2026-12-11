## Why

SonarQube MCP was set up on the AzDO MCP frame, but the family has moved on: Outlook MCP and Intranet MCP use a newer
SDK, the `.slnx` solution format, Microsoft.Testing.Platform, stricter analyzers, a coverage gate and scripts that
set and audit the GitHub repository state in a repeatable way. SonarQube MCP already has the Linux job with the
licence check, the manual builder and a first `build/Setup-Repository.ps1`, but its SDK is 10.0.100, the solution is
`SonarMcp.sln`, there is no `.editorconfig`, no `.gitattributes`, no coverage gate, the manual is not built in CI,
and the repository setup has no separate audit, no shared desired state and no `/setup-repository` command.

## What Changes

- Build frame: SDK 10.0.403 with Microsoft.Testing.Platform, `SonarMcp.sln` → `SonarMcp.slnx`,
  `Directory.Build.props` with the family's analyzer and build settings, `.editorconfig`, `.gitattributes`; fix the
  analyzer findings in a separate commit without behaviour change.
- CI: tests through `dotnet test --solution SonarMcp.slnx` with coverage, trx and failed-test annotations; coverage
  gate on `SonarMcp.Core` (`build/coverage-gate.ps1`); manual HTML built as artifact `manual-html`; the simulator
  end-to-end tests and the Linux job stay; check names stay.
- Repository setup as code like Intranet MCP: `build/RepositoryState.ps1` (desired state),
  `build/Setup-Repository.ps1` (apply, `-WhatIf`), `build/Test-RepositorySetup.ps1` (read-only audit) and the
  command `/setup-repository`. The existing certificate `CN=SonarQube MCP Manager` and its secrets are reused.
- Every reference to `SonarMcp.sln` (CI, release, integration workflow, docs, CLAUDE.md, tests) moves to the `.slnx`.

## Capabilities

### New Capabilities
- `build-frame`: build frame, analyzer settings, CI checks, coverage gate, manual in CI, unchanged process model.
- `repository-setup`: desired GitHub repository state, applied and audited by script and command.

### Modified Capabilities
- none

## Impact

- Build and CI files, `Directory.*.props`, solution file, test invocation, `build/` scripts, docs; code only where
  analyzers require it.
- New test-only package `Microsoft.Testing.Extensions.CodeCoverage` (same version as Intranet MCP) for the gate.
- No behaviour change for users; no new runtime package.

## Out of scope

- Process model: SonarQube MCP keeps one server process per client (standard model, decision 0009 in Intranet MCP);
  the Manager manages instances, permissions and approvals; no stdio bridge.
- Open changes `add-tray-manager` (theme check), `add-windows-packaging` (first release `v1.0.0`) and
  `add-write-tools` (archive after review) – untouched.
- A new signing certificate; changing repository settings from a cloud session.
