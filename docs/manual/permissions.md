# Permissions and approval

Every tool has one of three modes:

| Mode | Effect |
|---|---|
| **Allowed** | Runs immediately. Default for the read tools. |
| **Ask** | Every call needs your approval in SonarQube MCP Manager. Default for write tools (Phase 2). |
| **Blocked** | Refused. A tool blocked everywhere is not even offered to the AI. |

## Four levels

The most restrictive mode wins, from general to specific:

1. **Group** – `Overview`, `Findings` (Phase 2: `Comments`, `Status`; `System` cannot be blocked)
2. **Tool** – e.g. `sonar_analyze_rule`
3. **Instance** – groups and tools for one instance
4. **Project** – groups and tools for one project of an instance

A call over several projects asks once for all projects in Ask mode. The Manager edits these settings on
the page **Tools & permissions** ([Manager](manager.md)): a faded mode is inherited, ↺ removes an override.

![Tools and permissions](images/permissions.png)

Without the Manager, edit `permissions.json` in the data folder:

```json
{
  "groups": { "Findings": "Ask" },
  "tools": { "sonar_get_finding": "Allowed" },
  "instances": { "<instance id>": { "groups": { "Overview": "Allowed" } } },
  "projects": { "<instance id>/SHOP": { "tools": { "sonar_analyze_rule": "Blocked" } } }
}
```

The instance ID is in `instances.json`. The server picks up changes without restart.

## Approval

In Ask mode the server asks SonarQube MCP Manager over a named pipe of your Windows user. If the Manager
is not running, the call is refused with “SonarQube MCP Manager not running – approval not possible”.
No answer within the time limit counts as denied. The window names the client, tool, instance, project
and the data that would be sent:

![Tray menu and approval window](images/tray.png)

## Audit log

Every call is written to `logs\audit-YYYYMMDD.jsonl` (kept 30 days): time, client, tool, instance,
projects, number of findings, result, duration and whether the cache answered. **Metadata only** – no code, no
comment texts, no tokens. Finding keys are logged. The Manager's page **Log** shows and filters it:

![Log](images/log.png)
