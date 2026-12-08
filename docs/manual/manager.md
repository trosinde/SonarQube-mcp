# SonarQube MCP Manager

The Manager is the tray app for everything around the server: instances and tokens, which projects the AI
sees, tool permissions, approvals, MCP client setup and the log. It runs for your Windows user only and
needs no admin rights. The server (`sonar-mcp.exe`) works without it; only tools in mode **Ask** need the
Manager running.

![Overview](images/overview.png)

## Tray icon

| Icon | Meaning |
|---|---|
| Blue tile | All instances OK, servers running |
| Yellow dot | A token expires soon or an approval is waiting |
| Red dot | A token has expired or was rejected |
| Grey tile with pause bars | All server instances stopped |

Left click opens the Manager; right click opens the menu: the instances with their state, **Open manager**,
**Show open approval (N)**, **Stop all server instances** / **Resume all server instances**,
**Start with Windows** and **Exit**. “Start with Windows” writes only your user's `Run` key and starts the
Manager minimised to the tray. The setup turns it on; uninstalling removes it.

![Tray menu and approval window](images/tray.png)

## First start: setup wizard

Without an instance the Manager opens the wizard (later: **+ Instance**):

1. **Instance** – server URL (e.g. `https://sonar.example.local`), a name (suggested from the URL), the user
   token and optionally its expiry date. **Test connection** shows version, edition and the supported
   features. `http://` needs an extra tick. Nothing is saved until the test has passed.
2. **Projects** – tick the projects the AI may see. Unticked projects are hidden: every tool answers
   “no access” for them.
3. **MCP clients** – set up your AI clients (see below), or skip.
4. **Done** – restart the AI client and try a prompt.

![Setup wizard](images/wizard.png)

## Pages

| Page | What you do there |
|---|---|
| **Overview** | Server state with **Restart** (servers reload instances and permissions and drop caches) and **Stop**/**Resume**, figures for instances, tool calls today, errors and open approvals, the instances with version, token expiry and features¹, active AI sessions and clients. |
| **Instances** | Edit name, URL, default instance, `http://` permission, token expiry and reminder (3, 7, 14 or 30 days before). **Replace** enters a new token; a stored token is never shown again (“stored · ••••”). **Test connection**, **Projects …**, **Remove** (deletes the token too). |
| **Projects** | Per project the Blocker+High and all open findings, the severity × category matrix the AI gets from `sonar_overview`, branches and pull requests (Developer edition and above). **Hide from the AI** / **Show to the AI**, **Open in SonarQube**. |
| **Tools & permissions** | The tree group → tool → instance → project with **Allowed**, **Ask** and **Blocked**. A faded mode is inherited; **↺** removes an override. The right column shows the token's right on the project (read or no access) – a mode can only restrict it. See [Permissions and approval](permissions.md). |
| **MCP clients** | Claude Code (`claude mcp add`), Claude Desktop and VS Code (the config file is changed in place, other entries and comments stay, a `.bak` is written first) and OpenCode in WSL (a snippet with the WSL path). No config contains a token. |
| **Log** | Every tool call of the last 30 days – metadata only, no tokens, no code, no comment texts. Filters for period, client, instance and result; **Export**, **Open folder**, **Clear cache** (rule texts and project lists; running servers reload). A waiting call opens its approval window. |

![Instances](images/instances.png)

![Projects](images/projects.png)

![Tools and permissions](images/permissions.png)

![MCP clients](images/clients.png)

![Log](images/log.png)

¹ Features (branches, applications, portfolios) are read from the instance at every start and test. Tools and
values an instance cannot serve are hidden from the AI.

## Approvals

For a tool in mode **Ask** a window appears at the bottom right: “Claude Code wants to read findings in SHOP”,
with tool, instance, projects, the data sent and why it asks. **Allow** runs the call, **Deny** refuses it.
Without an answer the call is denied after 2 minutes (“Denied automatically in 1:24”). Several requests
stack; a call over several projects is asked once.

## Token reminders

When a token expires within its reminder days, the instance turns yellow and a notification appears once a
day. An expired or rejected token turns red; replace it on the **Instances** page.

## Appearance

The Manager follows the Windows app theme (light or dark) when it starts.

## Updates

The footer shows the version and the update state; see [Installation](installation.md#updates).
