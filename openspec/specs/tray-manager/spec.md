# tray-manager Specification

## Purpose
The tray app that manages instances and tokens, project visibility, tool permissions, approvals, MCP client setup and the log, without admin rights.

## Requirements

### Requirement: Tray app without admin rights
SonarQube MCP Manager SHALL run as a per-user tray app without admin rights. Only one instance SHALL run per
user; a second start SHALL bring the running one to the front. "Start with Windows" SHALL write only the
user's `Run` key under HKCU.

#### Scenario: Second start
- **WHEN** the Manager is started while it already runs
- **THEN** the running Manager shows its window and the second process exits

### Requirement: Tray status and menu
The tray icon SHALL show the overall state: running, attention (token expiring or approval waiting), error
(token expired or rejected) or stopped. The tray menu SHALL list the instances with their state and offer
"Open manager", "Show open approval (N)", "Stop all server instances" / "Resume all server instances",
"Start with Windows" and "Exit".

#### Scenario: Expired token turns the icon red
- **WHEN** the token of an instance has expired
- **THEN** the tray icon shows the error state and the tray menu marks the instance red

#### Scenario: Stop all
- **WHEN** the user chooses "Stop all server instances"
- **THEN** every running server rejects tool calls until "Resume all server instances"

### Requirement: Approval windows
For every approval request the Manager SHALL show a window with "<client> wants to <action> in <project>",
tool, instance, projects, the data sent and why it asks, a countdown "Denied automatically in m:ss", and
"Deny" / "Allow". Several requests SHALL stack. A window SHALL close when the request is answered, expires or
is withdrawn by the server.

#### Scenario: Countdown runs out
- **WHEN** an approval window is not answered for 2 minutes
- **THEN** it closes and the call is denied

### Requirement: Instances and tokens in the UI
The Instances page SHALL edit name, URL, default flag, plain-HTTP permission, token expiry and reminder days,
and SHALL ask about unsaved changes before leaving. A stored token SHALL never be shown again, only replaced;
it SHALL be entered in a password field and stored DPAPI-encrypted.

#### Scenario: Token not shown
- **WHEN** an instance with a stored token is opened
- **THEN** the token field shows "stored · ••••" and offers "Replace"

#### Scenario: Plain HTTP
- **WHEN** the URL starts with `http://` and the permission is not ticked
- **THEN** saving is refused

### Requirement: Connection test and token reminder
"Test connection" SHALL show version, edition, the features the instance supports and the number of projects,
and SHALL record a rejected token. A reminder SHALL be shown at most once a day when a token expires within
its reminder days.

#### Scenario: Rejected token
- **WHEN** the test gets HTTP 401
- **THEN** the instance is marked red with "token rejected" and the token is not echoed

### Requirement: Setup wizard
The first start and "+ Instance" SHALL open a wizard: instance (URL, name, token, expiry, test), projects
(choose which are visible to the AI), MCP clients, done. "Next" on the first step SHALL need a passed test
and SHALL then save the instance, its token and the hidden projects.

#### Scenario: Test before saving
- **WHEN** the connection test has not passed
- **THEN** the wizard does not continue and nothing is saved

### Requirement: Projects page with low data load
The Projects page SHALL show per project the number of Blocker+High findings and of all open findings, from
facet queries with `ps=1` in chunks of at most 50 projects, plus the severity × category matrix of
`sonar_overview` for the selected project and branch. Branches and pull requests SHALL be listed only when the
edition supports them. "Hide from the AI" SHALL add the project to the instance's hidden projects.

#### Scenario: Counts without findings
- **WHEN** the project list of an instance with 120 projects is loaded
- **THEN** the Manager sends facet queries with `ps=1` in three chunks and transfers no finding

### Requirement: Tools and permissions page
The page SHALL show the tree group → tool → instance → project with mode Allowed / Ask / Blocked, inherited
modes faded, a reset per override, a hint for each row, and the token's right per project (read or no
access). System tools SHALL be fixed to "always allowed" and Phase 2 groups to "Ask". Saving SHALL make
running servers reload.

#### Scenario: Instance blocked
- **WHEN** an instance is set to Blocked for a tool
- **THEN** its projects show Blocked as inherited

### Requirement: MCP client setup
The MCP clients page SHALL set up three tools with the path of `sonar-mcp.exe`, each with a command-line and a desktop
variant: Claude (Claude Code, Claude Desktop), GitHub Copilot (Copilot CLI, VS Code) and OpenCode (OpenCode, OpenCode
Desktop). Config files SHALL keep all other entries and comments and SHALL be backed up first; a broken config SHALL be
reported and left unchanged.

#### Scenario: Broken config
- **WHEN** `claude_desktop_config.json` cannot be parsed
- **THEN** the Manager shows "File faulty" with the problem and does not write the file

#### Scenario: Keep other servers
- **WHEN** the Claude Desktop config already lists other MCP servers
- **THEN** after writing they are unchanged and `sonarqube` is added

### Requirement: Client config files
The Manager SHALL write only its own entry `sonarqube`, into these files: Claude Desktop
`%APPDATA%\Claude\claude_desktop_config.json`, Copilot CLI `%USERPROFILE%\.copilot\mcp-config.json`, OpenCode
`%USERPROFILE%\.config\opencode\opencode.jsonc` or `opencode.json`, VS Code `%APPDATA%\Code\User\mcp.json` or
`.vscode\mcp.json` in a workspace.

#### Scenario: Entry in the workspace
- **WHEN** the user clicks "Workspace .vscode/mcp.json …" and picks a folder
- **THEN** `sonarqube` is added under `servers` in `.vscode\mcp.json` of that folder and the user file is unchanged

### Requirement: No secret in the client setup
No entry, command, prompt or client config SHALL contain a token, a server URL or a project key.

#### Scenario: No secret
- **WHEN** an instance with URL, token and projects is set up and the prompts, entries and commands are created
- **THEN** none of them contains the token, the server URL or a project key

### Requirement: Log page
The Log page SHALL show the tool calls of the last 30 days from the audit log (metadata only) with filters for
period, client, instance and result, a summary, export and "Clear cache", which deletes the cached rule texts
and makes running servers drop their caches. A waiting call SHALL open its approval window.

#### Scenario: Clear cache
- **WHEN** the user clicks "Clear cache"
- **THEN** the rule cache folder is emptied and running servers reload

### Requirement: Light and dark theme
The Manager SHALL follow the Windows app theme (light or dark) at start.

#### Scenario: Dark Windows
- **WHEN** Windows apps use the dark theme
- **THEN** the Manager starts with the dark colours

### Requirement: MCP clients page
The page SHALL show "Connect MCP clients", the note that each client starts `sonar-mcp.exe --stdio` itself and tokens stay
in the user profile, the program path with the note that it stays the same after updates and "Copy path", and one card per
tool: Claude, GitHub Copilot, OpenCode.

#### Scenario: Path shown
- **WHEN** the app runs from the installed location
- **THEN** the path `%LOCALAPPDATA%\SonarMcp\current\sonar-mcp.exe` is shown with "Copy path"

### Requirement: CLI and Desktop toggle
Each tool card SHALL have a toggle between its command-line and desktop side ("Claude Code | Claude Desktop", "Copilot CLI
| VS Code", "OpenCode | OpenCode Desktop") with a status dot on each half. It SHALL start on the command-line side and show
one side at a time.

#### Scenario: Toggle side
- **WHEN** the user clicks "Claude Desktop" on the Claude card
- **THEN** the card shows the Claude Desktop side with its status, entry and prompt

### Requirement: Content of a side
A side SHALL show its name, "CLI" or "Desktop", the status "set up", "not set up", "check" or "File faulty", the location,
the entry, the actions, the section "Setup prompt" with its target, "Show prompt"/"Hide prompt" and "Copy prompt", and the
test question. The prompt text SHALL be folded by default, and "Copy prompt" SHALL copy the full prompt in either state.

#### Scenario: Unfold prompt
- **WHEN** the user clicks "Show prompt"
- **THEN** the prompt text is shown and the button reads "Hide prompt"

#### Scenario: Copy a folded prompt
- **WHEN** the user clicks "Copy prompt" on the OpenCode side while the prompt is folded
- **THEN** the full OpenCode setup prompt is on the clipboard

### Requirement: Setup prompt per client
For Claude Code, Claude Desktop, Copilot CLI, VS Code and OpenCode (Windows and WSL) the Manager SHALL provide a setup
prompt in English that a user can paste into an AI assistant. It SHALL name the server name `sonarqube`, the program path
and the client's config location or command. A prompt that edits a file SHALL name the exact entry and tell the assistant
to back up the file first, change nothing else and keep the JSON valid.

#### Scenario: Claude Code prompt
- **WHEN** the Claude Code prompt is shown
- **THEN** it asks to run `claude mcp add --scope user sonarqube -- "<exe>" --stdio` and to check the result with `claude mcp list`

#### Scenario: Copilot CLI prompt
- **WHEN** the Copilot CLI prompt is shown
- **THEN** it asks to run `copilot mcp add sonarqube -- "<exe>" --stdio`, to replace an existing entry in `~/.copilot/mcp-config.json` and to check the result with `copilot mcp list`

#### Scenario: OpenCode prompt checks the version
- **WHEN** the OpenCode prompt is shown
- **THEN** it asks to run `opencode --version` first, names the entry `"sonarqube": {"type":"local","command":["<exe>","--stdio"],"enabled":true}`, puts it directly under “mcp” for OpenCode 1.x and under “mcp” → “servers” for 2.x, and tells the assistant not to move other servers between the two levels

#### Scenario: Claude Desktop prompt for an assistant with file access
- **WHEN** the Claude Desktop prompt is shown
- **THEN** it is marked "for an assistant with file access (e.g. Claude Code)" and names `claude_desktop_config.json` with the `mcpServers` entry

### Requirement: Test question
Each side with a setup prompt SHALL show a test question for after the client restart: “Show the severity matrix for all
projects.” and, when the Manager knows a visible project of the default instance, “Which rules cause the blocker and high
security findings in <project>?” with the key of the first one.

#### Scenario: Test question with a project
- **WHEN** SHOP is the first visible known project of the default instance
- **THEN** the test question includes “Which rules cause the blocker and high security findings in SHOP?”

#### Scenario: Hidden project
- **WHEN** the only known project is hidden from the AI
- **THEN** the test question is only “Show the severity matrix for all projects.”

### Requirement: GitHub Copilot CLI
For Copilot CLI the Manager SHALL offer "Write to config", which writes
`{"type":"local","command":"<exe>","args":["--stdio"],"tools":["*"]}` under `mcpServers` → `sonarqube` in
`%USERPROFILE%\.copilot\mcp-config.json`, and "Copy command" (`copilot mcp add sonarqube -- "<exe>" --stdio`). When
`copilot` is not on PATH the side SHALL say so; writing the file SHALL still work.

#### Scenario: Write without the CLI
- **WHEN** `copilot` is not on PATH and "Write to config" is clicked
- **THEN** the entry is written and the hint “Copilot CLI (“copilot”) not found on PATH – copy the command or write the file.” is shown

### Requirement: OpenCode configuration format
The Manager SHALL detect the OpenCode format from the existing file (2.x when `mcp` holds an object `servers`, otherwise
1.x), write the entry on that level (1.x: `mcp` → `sonarqube`, 2.x: `mcp` → `servers` → `sonarqube`), never move other
servers, and show "set up · format 1.x" or "set up · format 2.x".

#### Scenario: 2.x file
- **WHEN** `opencode.json` contains `"mcp": { "servers": { "other": { … } } }` and the entry is written
- **THEN** `sonarqube` is added under `mcp` → `servers`, `other` is unchanged and the status is "set up · format 2.x"

### Requirement: OpenCode entry on both levels
When the `sonarqube` entry exists both under `mcp` and under `mcp` → `servers`, the OpenCode side SHALL show "check"
(yellow) with the hint ““sonarqube” is under “mcp” and under “mcp” → “servers” – keep one”. "check" SHALL have no other
cause on the page.

#### Scenario: Entry on both levels
- **WHEN** `sonarqube` is under `mcp` and under `mcp` → `servers`
- **THEN** the OpenCode side shows "check" and the hint

### Requirement: OpenCode in WSL
The OpenCode side SHALL offer a switch "Windows | WSL". For WSL it SHALL show the entry with the program path as
`/mnt/<drive>/…`, the location `~/.config/opencode/opencode.json (in WSL)`, the status "copy to set up", only the action
"Copy JSON", and a WSL setup prompt; the Manager SHALL NOT write into WSL.

#### Scenario: WSL path
- **WHEN** the program path is `C:\Users\max.muster\AppData\Local\SonarMcp\current\sonar-mcp.exe` and WSL is chosen
- **THEN** the entry uses `/mnt/c/Users/max.muster/AppData/Local/SonarMcp/current/sonar-mcp.exe`

### Requirement: OpenCode Desktop
The OpenCode Desktop side SHALL show no entry and no prompt, but the text “No config of its own: uses the configuration of
the OpenCode server it connects to (Windows or WSL).” and the status of the OpenCode side.

#### Scenario: Desktop mirrors the CLI status
- **WHEN** OpenCode is set up
- **THEN** OpenCode Desktop shows "uses OpenCode config" in green

### Requirement: Remove a client entry
"Remove" SHALL be offered for Claude Code, Claude Desktop, Copilot CLI, VS Code (user file) and OpenCode on Windows. For a
config file it SHALL ask first, back the file up and remove only `sonarqube`; for OpenCode from both levels.

#### Scenario: Remove from OpenCode 2.x
- **WHEN** the user confirms "Remove" and `sonarqube` is under `mcp` → `servers` next to `other`
- **THEN** only `sonarqube` is removed and the side shows "not set up"

### Requirement: Clients on the overview
The Overview SHALL list Claude Code, Claude Desktop, GitHub Copilot CLI, VS Code / Copilot and OpenCode with "active", "set
up" or "not set up", or "check" when the config file is faulty. A running or recent session of OpenCode SHALL count for OpenCode whether it runs in Windows or WSL.

#### Scenario: All clients listed
- **WHEN** the Overview is shown
- **THEN** it lists the five clients with their status
