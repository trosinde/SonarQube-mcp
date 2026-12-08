# approval-flow Specification

## Purpose
Lets the user approve or deny calls in mode "Ask" in SonarQube MCP Manager and pause all servers.

## Requirements

### Requirement: Approval over the Manager
In mode "Ask" the server SHALL send the Manager client name, tool, instance, projects and a short summary over the named pipe (name with the user's SID, current user only, no network port) and wait. One approval SHALL cover all Ask projects of the call. Allow runs the call; Deny SHALL return "Denied by the user."; without an answer after 2 minutes the call SHALL be refused with "No answer – denied". While waiting the log SHALL show "waiting for approval".

#### Scenario: One approval for many projects
- **WHEN** Overview is "Ask" and `sonar_overview` covers SHOP, OPS and LEGACY
- **THEN** one request titled "Claude Code wants to run sonar_overview in SHOP, OPS, LEGACY" is sent

### Requirement: Manager not running
When the Manager does not run, calls in mode "Ask" SHALL be refused at once with "SonarQube MCP Manager not running – approval not possible"; Allowed calls SHALL run.

#### Scenario: No Manager
- **WHEN** a tool in mode "Ask" is called and no Manager runs
- **THEN** the call is refused and no request goes to SonarQube

### Requirement: Pause
Stop in the Manager SHALL pause every server instance: calls return "Paused by the user" until Resume.

#### Scenario: Paused
- **WHEN** the Manager paused the servers
- **THEN** `sonar_overview` fails with "Paused by the user – resume in SonarQube MCP Manager."
