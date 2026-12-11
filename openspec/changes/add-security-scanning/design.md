# Design

## Context

- The repository is public, .NET 10, with a WPF tray app; with `EnableWindowsTargeting` (passed to `dotnet restore`)
  its packages restore on Linux. `ci.yml` builds and tests on Windows and Linux.
- Code scanning is free for public repositories; CodeQL default setup is not enabled here, so an advanced setup
  (own workflow) can upload results.
- Other MCP servers of the owner get the same change with the same job names, so the checks look alike everywhere.
- `build/Build-Release.ps1` restores, tests, publishes self-contained (win-x64), signs, packages and writes
  `SHA256SUMS.txt`; `release.yml` then checks the mandatory assets and creates the GitHub release.

## Goals / Non-Goals

**Goals:**
- SAST on every pull request and push to `main`, and weekly.
- SCA that blocks on high or critical vulnerabilities, in CI and as the last gate of a release.
- A CycloneDX SBOM per release, ready for Dependency-Track.

**Non-Goals:**
- Required status checks (repository setting, owner decision).
- Automatic upload to Dependency-Track.
- Covering the .NET runtime of the self-contained publish (it follows the SDK in `global.json`).

## Decisions

### D1 SAST with GitHub CodeQL, `build-mode: none`

CodeQL for C# with `build-mode: none` reads the sources without compiling, so it runs on `ubuntu-latest` and needs no
Windows build. Query suite `security-and-quality` (security queries plus maintainability findings). Results go to
Security › Code scanning; the job only fails on analysis errors, not on alerts – alerts are triaged there.

Alternatives: Semgrep (good rules, but the C# coverage is shallower and the full rule set needs a Semgrep account –
rejected); SonarQube Cloud (strong, but needs an account, a token secret and a project per repository – rejected for
now, could be added later); CodeQL with `autobuild` or manual build (more precise data flow, but needs a Windows
runner and doubles the CI time – rejected while `none` gives results).

### D2 SBOM with the CycloneDX .NET tool, scoped by `build/sbom.slnf`

`dotnet-CycloneDX` (tool `CycloneDX`, pinned version) reads the restore output (`project.assets.json`) and writes a
CycloneDX JSON SBOM with NuGet package URLs – the format Dependency-Track imports. It runs after `dotnet restore` with
`--disable-package-restore`, so the SBOM shows exactly what was restored. Spec version 1.6: Grype and
Dependency-Track read it; the tool's default 1.7 was not recognised by the Grype version tested. The solution filter `build/sbom.slnf` lists
the shipped executables; the tool follows their project references. Test projects, fakes and tools do not ship and
are not in the SBOM (the tool's `--exclude-test-projects` only recognises projects with `Microsoft.NET.Test.Sdk` or
`IsTestProject`, which the xUnit v3 projects do not all have).

Alternatives: Syft / `anchore/sbom-action` on the source tree (finds packages from `*.csproj` and assets files, but
mixes test projects in and is less exact for transitive NuGet packages – rejected); the whole solution (test-only
packages in the product SBOM – rejected); `dotnet list package --vulnerable` (no SBOM, NuGet advisories only –
rejected).

### D3 Scan with Grype, fail on high or critical

`anchore/scan-action` runs Grype on the SBOM with `severity-cutoff: high` and `fail-build: true`; the table of
findings is printed in the job log. Grype matches the NuGet package URLs against the GitHub Advisory Database and NVD
and works on Linux and Windows runners, so CI and release use the same action. The action is pinned to a release
(`v7.4.3`), because the moving `v7` tag still installed an older Grype.

Alternatives: OSV-Scanner (good data, but no severity threshold to fail on – rejected); Dependabot alerts (useful
notifications, but a repository setting and not a pipeline gate – may be enabled in addition); Dependency-Track
itself (needs the self-hosted server reachable from the runner – later, as a consumer of the SBOM).

A real high or critical finding is fixed by updating the package in `Directory.Packages.props`. Ignoring a finding is
only allowed with a `.grype.yaml` entry that names the vulnerability and the reason, reviewed in a pull request.

### D4 Release gate in `release.yml`, after packaging

Three steps run in the release job after `Build-Release.ps1` and before "Create GitHub release": SBOM from the
release build's restore (same tool and `build/sbom.slnf`, version = tag), Grype scan with the same threshold, then
the SBOM is copied to `artifacts/release/SonarMcp-<version>-sbom.cdx.json` and its hash is added to
`SHA256SUMS.txt` (same line format, sorted by name). The asset check lists the SBOM as mandatory, so no release
ships without it. A failed scan stops the job before anything is published.

`Build-Release.ps1` stays unchanged: it is also run locally, where the scanner may not be installed, and other
changes to it are in flight. The checksum file is therefore extended in the workflow, not rewritten.

Alternatives: a separate Linux job before the release job (scans a fresh restore of the tag, not the release build,
and needs artifact transfer – rejected); SBOM inside `Build-Release.ps1` (local builds would need the tools –
rejected).

### D5 Not required yet

The ruleset is not changed. The owner may add `CodeQL (C#)` and `SCA (dependencies)` as required checks later (for
example in `build/RepositoryState.ps1`, where it exists). Until then a red SCA job is visible on the pull request but
does not block the merge; the release gate blocks regardless.

## Risks / Trade-offs

- A new advisory can turn the weekly or a pull request run red without a code change → that is the purpose; fix by a
  package update.
- `build-mode: none` misses some data flow that a full build would show → accepted; revisit with a Windows build if
  results are thin.
- The Grype database is downloaded on every run (about a minute) → accepted.
