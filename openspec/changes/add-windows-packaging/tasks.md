# Tasks

## 1. Manager

- [x] 1.1 Velopack hooks in `Program.Main` (autostart on install, off before uninstall); verify Windows CI build
- [x] 1.2 `UpdateService` with GitHub default feed, `update.json`, confirmation and server exit; verify `UpdaterStatusTests`

## 2. Build

- [x] 2.1 `Build-Release.ps1`, `Test-ReleaseSignatures.ps1`, `dotnet-tools.json` (vpk); verify `signing-test.yml`
- [x] 2.2 `Build-Manual.ps1` + `ManualBuilder` (README order, placeholders); verify `Build-Manual.ps1 -SkipPdf`
- [x] 2.3 `release.yml` with mandatory assets; verify prerelease `v1.0.0-rc.1`
- [x] 2.4 `tools/Screenshots` + `screenshots.yml`; verify artifact on the PR

## 3. Docs and release

- [x] 3.1 Installation, updates, uninstall, release and screenshots documented; verify `openspec validate --all --strict`
- [x] 3.2 Screenshots committed from the artifact; verify manual PDF without placeholders
- [ ] 3.3 First release `v1.0.0` (signed); verify release assets and an install/update on Windows
