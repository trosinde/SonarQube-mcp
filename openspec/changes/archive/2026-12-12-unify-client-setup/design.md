# Design

Artboard: `docs/ui-proposal/ClientsTools.dc.html`. Template: change `unify-client-setup` of trosinde/AzDO-mcp (D1–D6);
the decisions are the same, adapted to this server. D7–D10 are specific to this Manager.

## D1 Tool cards instead of client cards

`ClientsViewModel.Tools` holds three `ToolCard`s. A `ToolCard` has a `Cli` and a `Desktop` side (`ClientCard`) and
`IsDesktop`; `Active` is the shown side. `ShowCliCommand` / `ShowDesktopCommand` switch. `ClientsViewModel.Cards` is the
flat list of the five configurable sides (Claude Code, Claude Desktop, Copilot CLI, VS Code, OpenCode). OpenCode Desktop
is a `ClientCard` without `Kind` and without prompt (`IsInfoOnly`); its status mirrors the OpenCode side.

## D2 Copilot CLI

`ClientKind.CopilotCli`, file `%USERPROFILE%\.copilot\mcp-config.json`, key `mcpServers`, entry
`{"type":"local","command":"<exe>","args":["--stdio"],"tools":["*"]}`, command
`copilot mcp add sonarqube -- "<exe>" --stdio`. When `copilot` is not on PATH (`FindCopilotCli`) the side shows
"Copilot CLI (“copilot”) not found on PATH – copy the command or write the file."; writing the file works without the CLI.

## D3 OpenCode format

`OpenCodeFormat` = `V1` (servers directly under `mcp`) or `V2` (under `mcp` → `servers`). `mcp.servers` is an object →
`V2`, else `V1`; no file → `V1`. Writing uses the detected level and never moves other servers. Detection finds the entry
on either level; on both levels the status is "check" with the hint "“sonarqube” is under “mcp” and under “mcp” →
“servers” – keep one". The status shows the format: "set up · format 1.x" / "set up · format 2.x". The file is
`opencode.jsonc`, or `opencode.json` if only that exists.

## D4 OpenCode in WSL

`ClientKind.OpenCodeWsl` stays for the WSL entry and prompt; `ClientKind.OpenCode` is the Windows file. `ToWslPath` turns
`C:\Users\…` into `/mnt/c/Users/…`. The OpenCode side has `IsWsl`; with WSL the entry, location and prompt switch, the only
action is "Copy JSON" and the status is "copy to set up", because the Manager cannot see the file in WSL.

## D5 Folded prompt

`ClientCard.IsPromptOpen`, `TogglePromptCommand`, `PromptToggleText`. Folded by default. `CopyPromptCommand` copies the
full prompt in either state.

## D6 Texts

Prompts, prompt targets, status and messages are those of the template with the names of this server; "PATs" becomes
"tokens". No prompt, command or client file contains a token, a server URL or a project key.

## D7 Remove

"Remove" stays on every side whose entry the Manager can write: Claude Code (`claude mcp remove`), Claude Desktop,
Copilot CLI, VS Code (user file) and OpenCode on Windows. For OpenCode it removes the entry from both levels, so the side
shows "not set up" afterwards. It asks first and keeps a backup.

## D8 Test question

Template text with the questions of this server: “Show the severity matrix for all projects.” and, when a project is
known, “Which rules cause the blocker and high security findings in <project>?”. SonarQube MCP Manager has a default
instance but no default project: <project> is the key of the first project of the default instance that is visible to the
AI and already known to the Manager. The key appears only in the test question on the page, never in a prompt.

## D9 Overview and client names

The Overview lists the five clients of `DetectAll`. OpenCode in Windows and WSL reports the same name in the handshake, so
both count for the row "OpenCode". As in the template the server shows Copilot clients as "VS Code / Copilot"; a session of
the Copilot CLI counts there, the row "GitHub Copilot CLI" shows "set up" or "not set up".

## D10 Dark theme

The view uses the brushes of `Colors.Light.xaml` / `Colors.Dark.xaml` (`SubRowBg`, `Text`, `OnAccent`) where the template
has fixed light colours, because this Manager follows the Windows app theme.
