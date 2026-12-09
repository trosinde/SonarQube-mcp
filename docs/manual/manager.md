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
| **Tools & permissions** | The tree group → tool → instance → project with **Allowed**, **Ask** and **Blocked**. A faded mode is inherited; **↺** removes an override. The right column shows the token's right on the project (read or no access) – a mode can only restrict it. **Comments** and **Status** start as **Blocked**: switch writing on per group, instance or project with **Allowed** or **Ask**. Their project rows show the token's write right from the last connection test (write, read only, no access, `?` before a test) and the effective result (e.g. “Ask”, “Blocked · no right”). **Max findings per job** limits one write (default 1000). See [Permissions and approval](permissions.md). |
| **MCP clients** | Each client card shows a **setup prompt**: **Copy prompt** and paste it into the AI client (Claude Code, OpenCode, Copilot Chat in agent mode; for Claude Desktop into Claude Code) – the assistant changes its own configuration. Below it the config snippet, and one-click actions: **Run** for Claude Code (`claude mcp add`), **Write to config** for Claude Desktop and VS Code (the file is changed in place, other entries and comments stay, a `.bak` is written first). No prompt or config contains a token. |
| **Log** | Every tool call of the last 30 days – metadata only, no tokens, no code, no comment texts. Filters for period, client, instance and result; **Export**, **Open folder**, **Clear cache** (rule texts and project lists; running servers reload). A waiting call opens its approval window. The filter **Write jobs and previews** shows the dry runs and writes; selecting a job shows its preview, approval, the result per finding (done, skipped, failed, with the reason) and **Undo** for a status job. |

![Instances](images/instances.png)

![Projects](images/projects.png)

![Tools and permissions](images/permissions.png)

![Writing switched on for SHOP in the Status group, with the token rights](images/permissions-write.png)

![MCP clients](images/clients.png)

![Log](images/log.png)

![Write job with result per finding and Undo](images/log-jobs.png)

¹ Features (branches, applications, portfolios) are read from the instance at every start and test. Tools and
values an instance cannot serve are hidden from the AI.

## Approvals

For a tool in mode **Ask** a window appears at the bottom right: “Claude Code wants to read findings in SHOP”,
with tool, instance, projects, the data sent and why it asks. **Allow** runs the call, **Deny** refuses it.
Without an answer the call is denied after 2 minutes (“Denied automatically in 1:24”). Several requests
stack; a call over several projects is asked once.

A write is asked when it is executed, not at the dry run. The window names the action and count (“Claude
Code wants to accept 19 findings in SHOP”), the rule, the preview and how many findings changed since it,
the comment and the first 10 findings. The button says what happens: **Allow – accept 19**.

![Approval window of a write](images/approval-write.png)

## Undo

A job that accepted findings or marked them as false positive can be undone from the **Log**: select the job
and click **Undo – reopen 17**. The Manager first reads the findings again (a dry run of its own) and asks
for confirmation with the number of findings that still have the status the job set; findings someone
changed since then stay as they are. The findings are reopened with the comment
«[AI-assisted review] Undo of job j-…» as a new job with step “undo” and client “SonarQube MCP Manager”;
the old job shows “undone”. Comments cannot be undone.

## Token reminders

When a token expires within its reminder days, the instance turns yellow and a notification appears once a
day. An expired or rejected token turns red; replace it on the **Instances** page.

## Appearance

The Manager follows the Windows app theme (light or dark) when it starts.

## Updates

The footer shows the version and the update state; see [Installation](installation.md#updates).
