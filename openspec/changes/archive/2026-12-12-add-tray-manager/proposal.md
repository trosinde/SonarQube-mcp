# Proposal

## Why

Instances, tokens, tool permissions and approvals have been managed on the command line and in JSON files so far.
Mode "Ask" needs a running Manager that shows approval windows. Users need one place that shows whether the
server works, when a token expires and what the AI did, without admin rights.

## What Changes

- New `src/SonarMcp.Manager.Core` (net10.0, testable on Linux): view models, named-pipe host for approvals,
  connection tester use, project catalog (counts via facets), client setup, autostart, token reminders.
- New `src/SonarMcp.Manager` (WPF, net10.0-windows): tray icon with status, tray menu, approval windows and the
  pages Overview, Instances, Projects, Tools & permissions, MCP clients, Log and a setup wizard. Light and dark
  theme follow the Windows app theme.
- Core: `ConnectionTester` shared by the `instance test` CLI and the Manager; token traffic light
  (`ExpiryClassifier`) with reminder days per instance; `SonarSessionFactory.ClearCaches()` on "Reload".
- Velopack, installer and updates stay out (Change 5).

## Capabilities

### New Capabilities
- `tray-manager`: tray app, pages, setup wizard, token handling in the UI, client setup, log view, autostart.

### Modified Capabilities
- none (the approval protocol of `approval-flow` is used as specified)

## Impact

- New projects `SonarMcp.Manager.Core` and `SonarMcp.Manager` in `SonarMcp.sln`; no new NuGet packages
  (tray via WinForms `NotifyIcon`, own MVVM helpers).
- `SonarMcp.Core/Instances` (`Instance.ReminderDays`, `InstanceStatus`, `ConnectionTester`),
  `SonarMcp.Core/Sonar` (`HasBranches`, `ClearCaches`), `SonarMcp.Server` (reload clears caches).
- Tests in `tests/SonarMcp.Tests/ManagerTests.cs`; the WPF project is built on Windows CI.
