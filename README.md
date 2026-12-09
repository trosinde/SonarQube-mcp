# SonarQube MCP Server

Gives AI agents (Claude Code, OpenCode, VS Code / Copilot) the SonarQube findings of your projects –
**numbers first, details on request**, with as little data as possible:

1. **`sonar_overview`** – severity × category matrix per project and in total (Security, Reliability,
   Maintainability × Blocker … Info). Only counts, served from a 5-minute cache.
2. **`sonar_findings_by_rule`** – which kinds of defects, how many, in which projects and how many files.
3. **`sonar_analyze_rule`** – all findings of one rule *with the code around them* and the rule text once,
   so the AI can judge many similar findings together (real problem, acceptable, false positive).
4. **`sonar_get_finding`** – one finding in detail: more code, comments, change history.

Plus `sonar_list_branches` (branches and pull requests), `sonar_list_instances` and `ping`.
For a rule with 40 findings that is about 4 calls instead of more than 100.

The tray app **SonarQube MCP Manager** is where you set it up and stay in control:

![SonarQube MCP Manager – overview](docs/assets/hero.png)

> **Status:** Phase 1, changes 1–5 of the [concept](docs/konzept/sonarqube-mcp-konzept.md) –
> the server only reads; it is tested end to end against a simulator and nightly against SonarQube
> Community Build and 9.9 LTA. The tray app **SonarQube MCP Manager** manages instances, tokens,
> permissions, approvals and client setup. Releases ship a per-user setup with updates, a portable zip and
> the manual as PDF. Writing (comment, accept, false positive) follows in Phase 2.
>
> **[Manual](docs/manual/README.md)** – installation, instances, all tools, permissions, troubleshooting.

## What the Manager shows

| | |
|---|---|
| ![Projects](docs/assets/feature-projects.png) | **Projects** – the same severity × category matrix the AI gets from `sonar_overview`, per project and branch. Hide a project from the AI with one click. |
| ![Permissions with approval window](docs/assets/feature-permissions.png) | **You decide** – every tool Allowed, Ask or Blocked per group, instance and project. In Ask mode an approval window shows what would be sent before anything leaves SonarQube. |
| ![MCP clients](docs/assets/feature-clients.png) | **MCP clients** – registers the server in Claude Code, Claude Desktop, VS Code and OpenCode (WSL). No token ever goes into a client configuration. |
| ![Log](docs/assets/feature-log.png) | **Log** – every tool call with client, project, number of findings, duration and result. Metadata only. |

The pictures show placeholder data. More in the [manual](docs/manual/manager.md).

## Supported SonarQube versions

| Version | Severities | Categories |
|---|---|---|
| 10.8 and newer (incl. 2025.x, Community Build) | Blocker, High, Medium, Low, Info | Security, Reliability, Maintainability |
| 10.2 – 10.7 | High, Medium, Low | Security, Reliability, Maintainability |
| up to 10.1 (legacy) | Blocker, Critical, Major, Minor, Info | Vulnerability, Bug, Code Smell → mapped to the three categories |

The server detects version and edition by itself. Severities are returned as your server names them
(field `severityModel`: `mqr` or `legacy`); they are never converted.

## Set up

1. Create a **SonarQube user token** (My Account → Security) – ideally one only for this server, with an
   expiry date. The token's user needs **Browse** on the projects you want to analyse.
2. Download `SonarMcp-win-Setup.exe` from the GitHub Releases and run it – no admin rights; it installs
   `SonarMcp.Manager.exe` and `sonar-mcp.exe` and keeps them up to date
   ([installation](docs/manual/installation.md)). Or use the portable zip, or build it yourself.
3. Add your instance – in **SonarQube MCP Manager** (`SonarMcp.Manager.exe`, the setup wizard opens at the
   first start, see the [manual](docs/manual/manager.md)) or on the command line; the token is read from the input and stored encrypted for your Windows user (DPAPI):

   ```powershell
   sonar-mcp.exe instance add PROD https://sonar.example.local
   sonar-mcp.exe instance test PROD
   ```

   `instance test` shows version, edition, severity model and how many projects the token can browse.
   More: `sonar-mcp.exe instance list | set-token | hide | unhide | remove`.

4. Register the server in your MCP client – the Manager's page **MCP clients** does this for Claude Code,
   Claude Desktop, VS Code and OpenCode (WSL) – or by hand, e.g. Claude Code:

   ```powershell
   claude mcp add sonarqube -- "C:\Path\To\sonar-mcp.exe" --stdio
   ```

   OpenCode in WSL2 can start the Windows `sonar-mcp.exe` the same way.

## Example prompts

- “Show the severity matrix for all projects.”
- “List the blocker security findings in project SHOP.”
- “Analyse all findings of rule java:S2077 and tell me which ones are real.”
- “Explain finding AY1x… and show the code.”

## Safety

- Read only: the server calls only GET endpoints of the SonarQube Web API.
- The token is never shown to the AI, never written to logs or client configurations.
- Every tool can be set to **Allowed**, **Ask** or **Blocked** – globally, per instance or per project
  (`permissions.json`, edited in the Manager). Projects can be hidden completely.
- Every call is logged (metadata only, no code, no token) under `%LOCALAPPDATA%\SonarMcpData\logs`.

## Licence

[MIT](LICENSE)
