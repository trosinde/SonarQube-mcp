# Design

## Decisions

**Two projects.** Everything that can run without WPF lives in `SonarMcp.Manager.Core` (net10.0) and is unit
tested on Linux and Windows: view models, the pipe host, client config writers, the project catalog. The WPF
project only holds XAML, the tray icon, dialogs and the Windows-only bits (Run key, theme detection). It uses
`EnableWindowsTargeting`, so it also builds on Linux; it runs only on Windows.

**No new packages.** MVVM helpers (`ObservableObject`, `RelayCommand`, `AsyncCommand`) are a few lines; the
tray icon is WinForms `NotifyIcon` with an icon drawn at runtime (tile, matrix cells, lens, status dot). A
borderless WPF window replaces the WinForms context menu so it matches the theme.

**Pipe host.** `ManagerHost` serves the named pipe of `approval-flow` (`SonarMcp-<SID>`, `CurrentUserOnly`).
It tracks running servers (client, PID, last call), pending approvals, pause/resume and reload. Reload makes
every server re-read instances and permissions and drop its caches (`SonarSessionFactory.ClearCaches`).

**Tokens in the UI.** A token is typed into a `PasswordBox` and handed to the view model in code-behind; it is
never bound, never shown again and the box is cleared after save. A stored token shows as "stored · ••••" with
"Replace". A test before saving (`persist: false`) uses the typed token without writing anything.

**Counts.** The project list shows Blocker+High and all open findings per project from two `issues/search`
calls with facet `projects` and `ps=1`, in chunks of 50 project keys. The matrix is the one `sonar_overview`
returns. Branch lists only for editions that have branches.

**Theme.** Colours live in `Colors.Light.xaml` / `Colors.Dark.xaml` with identical keys; at start the one
matching `AppsUseLightTheme` (HKCU) is merged before the styles, and `ThemeMode` is set accordingly.

**Client setup.** Claude Desktop and VS Code configs are JSON(C) files: the Manager adds or removes only its
`sonarqube` entry, keeps comments and other entries, and writes a `.bak` first. Claude Code is set up with the
`claude mcp add` CLI. OpenCode (WSL) gets a snippet with the WSL path of `sonar-mcp.exe`. No config ever holds
a token: the server reads it from the DPAPI store.

## Risks

- XAML bindings are not checked at build time; the view models are, and Windows CI builds the WPF project.
- WPF `ThemeMode` is still marked experimental (`WPF0001` suppressed).
