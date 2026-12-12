# Proposal

## Why

The page "MCP clients" covers Claude Code, OpenCode in WSL, Claude Desktop and VS Code as four unrelated cards of equal
size; the setup prompts take most of the page. GitHub Copilot CLI and OpenCode on Windows are missing, and the entry for
OpenCode only fits the format of OpenCode 1.x: since 2.x, OpenCode keeps servers under `mcp` → `servers`.

All MCP servers of the family (AzDO, SonarQube, Dependency-Track, Polarion, Intranet, Outlook) get the same client page.
The template is the change `unify-client-setup` of trosinde/AzDO-mcp; where this change leaves something open, the
AzDO MCP Manager decides.

## What Changes

- **Three tool cards** – Claude, GitHub Copilot, OpenCode – each with a toggle between its command-line and desktop
  variant: "Claude Code | Claude Desktop", "Copilot CLI | VS Code", "OpenCode | OpenCode Desktop". The card starts on the
  command-line side and shows one side at a time; each half of the toggle carries a status dot.
- **GitHub Copilot CLI** (new): entry in `%USERPROFILE%\.copilot\mcp-config.json` under `mcpServers`, command
  `copilot mcp add sonarqube -- "<exe>" --stdio`, detection, setup prompt.
- **OpenCode on Windows** (new) in addition to WSL, with a switch "Windows | WSL". The Manager writes into the level the
  existing file uses (1.x: `mcp`, 2.x: `mcp` → `servers`), shows the detected format and never moves other servers.
  "check" appears only when the entry exists on both levels. The Manager still does not write into WSL.
- **OpenCode Desktop**: no configuration of its own; the side shows the status of OpenCode and a hint.
- **VS Code**: additionally "Workspace .vscode/mcp.json …", as in the AzDO MCP Manager.
- **Setup prompt folded**: "Show prompt" / "Hide prompt" unfolds the text; "Copy prompt" works while folded.
- **Test question per side** replaces the "Try it" list at the end of the page.
- **Remove** stays and also covers Copilot CLI and OpenCode on Windows (the AzDO MCP Manager has no "Remove").
- **Status texts** on the page as in the template: "set up", "not set up", "check", "File faulty", "copy to set up",
  "uses OpenCode config". "active" is shown on the Overview only, which lists all five clients.

## Capabilities

### New Capabilities
- none

### Modified Capabilities
- `tray-manager`: the requirement "MCP client setup" and new requirements for the page, Copilot CLI, OpenCode, the
  prompts and the test question.

## Impact

- `SonarMcp.Manager.Core`: `Clients/ClientSetup.cs`, `ViewModels/ClientsViewModel.cs`, client rows of `OverviewViewModel`.
- `SonarMcp.Manager`: `Views/ClientsView.xaml`, `Views/OverviewView.xaml` (three columns for the clients).
- `docs/ui-proposal/` (new), manual, README, screenshots, tests.
- No new packages, no change to the server, the tools or `SonarMcp.Core`.

## Out of scope

- Running `copilot mcp add` from the Manager: the command is copied or the file is written directly.
- Reading or writing files in WSL; "Remove" for the WSL entry or a VS Code workspace file.
