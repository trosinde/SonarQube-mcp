## 1. Build frame (branch `openspec/align-with-mcp-family`)

- [x] 1.1 `global.json`: SDK 10.0.403, `rollForward: latestFeature`, test runner Microsoft.Testing.Platform; verify Windows and Linux CI jobs restore with it
- [x] 1.2 `SonarMcp.sln` → `SonarMcp.slnx`, update every reference (CI, release, integration, docs, CLAUDE.md, tests); verify `grep -rn "SonarMcp.sln\b"` finds only OpenSpec changes and the concept
- [x] 1.3 `Directory.Build.props` with the family settings, `.editorconfig`, `.gitattributes` (design S1); verify CI build
- [x] 1.4 Fix analyzer findings in a separate commit without behaviour changes (design S2); verify `Build and test (Windows)` green

## 2. CI

- [x] 2.1 Tests through `dotnet test --solution SonarMcp.slnx` with coverage and trx, failed-test annotations; verify in the CI log
- [x] 2.2 Measure Core coverage and switch the gate on (design S3): measured 89 % (3238 of 3637 lines), gate at 80 %; verify step "Coverage gate" prints the value
- [x] 2.3 Linux job on `.slnx` with `dotnet test` and `build/check-licenses.py SonarMcp.slnx`; verify `Core tests (Linux) and licences` green
- [x] 2.4 Step "Build manual (HTML)" and artifact `manual-html`; verify in the CI run
- [x] 2.5 `Build-Release.ps1` and `integration.yml` on `.slnx` and `dotnet test`; verify `signing-test.yml` green (the nightly `integration.yml` runs after the merge)

## 3. Repository setup as code

- [x] 3.1 Copy `RepositoryState.ps1`, `Setup-Repository.ps1`, `Test-RepositorySetup.ps1` and `/setup-repository` from Intranet MCP and adapt names (design S5); verify by the owner's dry run in 3.2 (no PowerShell in the cloud session)
- [ ] 3.2 Owner, local Claude Code with `gh`: `/setup-repository` – dry run lists only the three known differences, apply, audit all `OK`

## 4. Close

- [ ] 4.1 `openspec validate --all --strict`, CI green, pull request, owner review
- [ ] 4.2 After merge: `openspec archive align-with-mcp-family`
