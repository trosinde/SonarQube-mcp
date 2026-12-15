# Tasks

## 1. Updates

- [x] 1.1 `UpdateSettings.CheckInterval` and `IncludePrereleases` (D2). Verify: `UpdaterStatusTests`
- [x] 1.2 GitHub source follows prereleases for a prerelease installation. Verify: CI build
- [x] 1.3 Check every six hours in the running Manager. Verify: CI build
- [x] 1.4 Manual: schedule and prerelease channel. Verify: manual HTML in CI

## 2. Check

- [x] 2.1 `openspec validate --all --strict`
- [ ] 2.2 Owner check on Windows: install release N, publish N+1, the footer offers it, after confirming the Manager restarts in the tray as N+1
