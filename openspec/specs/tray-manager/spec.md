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
The MCP clients page SHALL set up Claude Code, Claude Desktop, VS Code and OpenCode (WSL) with the path of
`sonar-mcp.exe`. Config files SHALL keep all other entries and comments and SHALL be backed up first; a broken
config SHALL be reported and left unchanged. No snippet or config SHALL contain a token.

#### Scenario: Broken config
- **WHEN** `claude_desktop_config.json` cannot be parsed
- **THEN** the Manager shows the problem and does not write the file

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
