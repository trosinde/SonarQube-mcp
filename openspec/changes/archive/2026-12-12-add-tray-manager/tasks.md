# Tasks

## 1. Core

- [x] 1.1 `ConnectionTester` shared by CLI and Manager, errors scrubbed; verify `ConnectionTesterTests`
- [x] 1.2 Token traffic light and reminder days; verify `ExpiryTests`
- [x] 1.3 Reload clears the server caches; verify `LogViewModelTests.Clear_cache_deletes_rule_texts`

## 2. Manager.Core

- [x] 2.1 Pipe host with servers, approvals, pause/resume; verify `ManagerHostTests`
- [x] 2.2 Client setup for Claude Code, Claude Desktop, VS Code, OpenCode (WSL); verify `ClientSetupTests`
- [x] 2.3 Overview and tray status; verify `OverviewViewModelTests`, `MainViewModelTests`
- [x] 2.4 Instances page with token handling; verify `InstancesViewModelTests`
- [x] 2.5 Projects page with facet counts and matrix; verify `ProjectsViewModelTests`
- [x] 2.6 Tools & permissions tree; verify `PermissionsViewModelTests`
- [x] 2.7 Log page; verify `LogViewModelTests`
- [x] 2.8 Setup wizard; verify `SetupWizardTests`
- [x] 2.9 Approval window model; verify `ApprovalViewModelTests`

## 3. WPF

- [x] 3.1 Tray icon, tray menu, approval windows, main window and pages; verify `dotnet build SonarMcp.sln` (Windows CI)
- [x] 3.2 Light and dark theme, all pages, tray and approval windows; verify manual check on Windows
- [x] 3.3 Manual and developer docs; verify `openspec validate --all --strict`
- [x] 3.4 Screenshots of the real app in `docs/manual/manager.md`; verify manual check on Windows
