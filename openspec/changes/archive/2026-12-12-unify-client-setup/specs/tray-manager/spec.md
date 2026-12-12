## MODIFIED Requirements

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

## ADDED Requirements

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
