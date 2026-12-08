# Proposal

## Why

Phase 1 ends with a first release. Users need a setup without admin rights, updates without manual
downloads, a portable alternative, signed files they can check, and the manual as PDF.

## What Changes

- Velopack in `SonarMcp.Manager`: per-user setup to `%LOCALAPPDATA%\SonarMcp`, install/uninstall hooks
  (autostart on/off), updates from GitHub Releases with a warning before servers are stopped; `update.json`
  can name another feed or turn updates off. The portable zip has no updater.
- `build/Build-Release.ps1`: publish both executables self-contained (win-x64), build the manual PDF, sign,
  `vpk pack`, portable zip, signature verification, `SHA256SUMS.txt`.
- `build/Build-Manual.ps1` + `build/ManualBuilder`: `docs/manual` → one HTML → PDF (headless Edge).
- `build/Test-ReleaseSignatures.ps1`, workflows `release.yml` (tag `v*.*.*`) and `signing-test.yml`.
- `tools/Screenshots` + `screenshots.yml`: pictures of the real Manager for the manual.

## Capabilities

### New Capabilities
- `windows-packaging`: setup, updates, portable zip, signing, release workflow, manual PDF, screenshots.

### Modified Capabilities
- none

## Impact

- New NuGet packages, approved by the owner: `Velopack` (MIT) in `SonarMcp.Manager`, `Markdig` (BSD-2-Clause)
  only in the build tool `build/ManualBuilder` (not shipped). Local tool `vpk` in `dotnet-tools.json`.
- `SonarMcp.Manager.Core`: `UpdateService`, `UpdateSettings`; footer shows the update state.
- Secrets `SIGNING_PFX_BASE64`, `SIGNING_PFX_PASSWORD` (set up in change 0) are used only by `release.yml`.
