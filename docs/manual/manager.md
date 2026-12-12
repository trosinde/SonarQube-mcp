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
| **MCP clients** | One card per tool – Claude, GitHub Copilot, OpenCode – with a toggle between command line and desktop, the status, the entry, one-click setup and a setup prompt to copy. See [MCP clients](#mcp-clients). |
| **Log** | Every tool call of the last 30 days – metadata only, no tokens, no code, no comment texts. Filters for period, client, instance and result; **Export**, **Open folder**, **Clear cache** (rule texts and project lists; running servers reload). A waiting call opens its approval window. The filter **Write jobs and previews** shows the dry runs and writes; selecting a job shows its preview, approval, the result per finding (done, skipped, failed, with the reason) and **Undo** for a status job. |

![Instances](images/instances.png)

![Projects](images/projects.png)

![Tools and permissions](images/permissions.png)

![Writing switched on for SHOP in the Status group, with the token rights](images/permissions-write.png)

![Log](images/log.png)

![Write job with result per finding and Undo](images/log-jobs.png)

¹ Features (branches, applications, portfolios) are read from the instance at every start and test. Tools and
values an instance cannot serve are hidden from the AI.

## MCP clients

For your AI assistant to use the SonarQube tools, it must know the server. The page “MCP clients” adds it with one click or provides a prompt with which the assistant sets itself up.

![Connect MCP clients with one card per tool](images/clients.png)

The entry is the same for all clients:

| Item | Value |
|---|---|
| Server name | `sonarqube` |
| Program | `%LOCALAPPDATA%\SonarMcp\current\sonar-mcp.exe` (written out in the entry). For the portable version, the path in the extracted folder. For OpenCode in WSL, the same path as `/mnt/c/…`. |
| Argument | `--stdio` |

The entry contains no token, no server URL and no project key. Tokens stay encrypted in your user profile, never in a client configuration. At the top of the page, “Program” shows the path to the server with “Copy path” and the note “The path stays the same after updates. Every change makes a backup of the client file first.”

### One card per tool

Each card has a toggle at the top right between the command-line and the desktop variant; it starts on the command-line side. A dot on each half of the toggle shows the status of that side, so you see both without switching.

| Tool | CLI | Desktop |
|---|---|---|
| Claude | Claude Code | Claude Desktop |
| GitHub Copilot | Copilot CLI | VS Code |
| OpenCode | OpenCode | OpenCode Desktop |

A side shows its name, “CLI” or “Desktop”, the status, where the entry is written, the entry itself, the buttons, the section “Setup prompt” and the test question.

### Client status

| Status | Meaning |
|---|---|
| “set up” | The client has an entry for `sonar-mcp.exe`. For OpenCode with the detected format: “set up · format 1.x” or “set up · format 2.x”. |
| “not set up” | No entry yet |
| “check” (yellow) | OpenCode only: the entry `sonarqube` is under `mcp` and under `mcp` → `servers`. The side shows ““sonarqube” is under “mcp” and under “mcp” → “servers” – keep one”. |
| “File faulty” (red) | The configuration file of the client is not valid JSON. The Manager then writes nothing into it. |
| “copy to set up” | OpenCode in WSL: the Manager cannot see or write the file in WSL; copy the entry or the prompt. |
| “uses OpenCode config” | OpenCode Desktop: green when OpenCode is set up. |

If the Copilot CLI is not on the PATH, the Copilot CLI side says “Copilot CLI (“copilot”) not found on PATH – copy the command or write the file.” Writing the file still works.

The “Overview” shows the clients at the bottom with “active”, “set up” or “not set up” (“check” if the file is faulty) and the link “Connect”. OpenCode in Windows and in WSL is one row there. Sessions of the Copilot CLI count for “VS Code / Copilot”.

### One-click setup

| Side | Button | What happens |
|---|---|---|
| Claude Code | “Run” | Runs `claude mcp add --scope user sonarqube -- "<path>\sonar-mcp.exe" --stdio` if the Claude Code CLI is found. Otherwise it shows “Claude Code CLI (“claude”) not found. Copy the command and run it in a terminal.” |
| Claude Code | “Copy command” | Copies the same command to the clipboard. Run it in a terminal. |
| Claude Desktop | “Write to config” | Adds the server under `mcpServers` in `%APPDATA%\Claude\claude_desktop_config.json` |
| Copilot CLI | “Write to config” | Adds the server under `mcpServers` in `%USERPROFILE%\.copilot\mcp-config.json` |
| Copilot CLI | “Copy command” | Copies `copilot mcp add sonarqube -- "<path>\sonar-mcp.exe" --stdio` to the clipboard |
| VS Code | “User mcp.json” | Adds the server under `servers` in `%APPDATA%\Code\User\mcp.json`, so it applies to all workspaces |
| VS Code | “Workspace .vscode/mcp.json …” | Asks for a workspace folder and adds the server to its `.vscode\mcp.json` |
| OpenCode (Windows) | “Write to config” | Adds the server to `%USERPROFILE%\.config\opencode\opencode.jsonc` (or `opencode.json` if only that file exists): directly under `mcp` for OpenCode 1.x, under `mcp` → `servers` for 2.x – the Manager takes the format the file already uses; a new file gets 1.x. Comments in the file are kept. |
| OpenCode (Windows, WSL) | “Copy JSON” | Copies the entry. With “OpenCode runs in: WSL” it uses the `/mnt/c/…` path. |
| OpenCode Desktop | “Copy config path” | OpenCode Desktop has no configuration of its own: it uses the configuration of the OpenCode server it connects to (Windows or WSL). |
| Claude Code | “Remove” | Runs `claude mcp remove --scope user sonarqube` |
| Claude Desktop, Copilot CLI, VS Code, OpenCode (Windows) | “Remove” | Asks first, then removes the entry from the file – for VS Code from the user file, for OpenCode from both levels |

When writing to a file:

- The Manager only changes its own entry `sonarqube`. Other servers and settings stay unchanged and are never moved.
- It first makes a backup next to the file: `<file>.sonar-mcp-backup-<YYYYMMDDhhmmss>`.
- It then reports “Added” with the path of the file and of the backup. If it cannot write, it reports “Not added” and “The file was not changed.” with the reason.

Then restart the client so it loads the server.

### Setup prompt

Each side with an entry has the section “Setup prompt”. The text is folded; “Show prompt” unfolds it, “Hide prompt” folds it again. “Copy prompt” copies the full text in both states. Paste it into the assistant; the assistant then sets up the server itself. This helps if you want to follow the entry or if a file was edited by hand.

| Side | Where to paste | What the prompt asks for |
|---|---|---|
| Claude Code | “Paste into Claude Code” | Run the command `claude mcp add …`, remove an existing entry first, check the result with `claude mcp list` |
| Claude Desktop | “for an assistant with file access (e.g. Claude Code)” | Edit `claude_desktop_config.json`, add or replace the entry under `mcpServers`, then restart Claude Desktop |
| Copilot CLI | “Paste into Copilot CLI” | Run `copilot mcp add …`, replace an existing entry in `~/.copilot/mcp-config.json`, check the result with `copilot mcp list` |
| VS Code | “Paste into Copilot Chat in agent mode” | Add or replace the entry under `servers` in the user file `mcp.json`, then open “MCP: List Servers” in VS Code and start `sonarqube` |
| OpenCode | “Paste into OpenCode” | Run `opencode --version` first, then add or replace the entry directly under `mcp` (1.x) or under `mcp` → `servers` (2.x), move no other servers, then restart OpenCode. With WSL the prompt names `~/.config/opencode/opencode.json` and the `/mnt/c/…` path. |

The prompts that edit a file ask the assistant to back it up first, change nothing else (no tokens, headers or other servers either) and keep the JSON valid. No prompt contains a token, a server URL or a project key, so you can pass them on safely.

### Test question

After restarting the client, check the setup with the test question shown on each side:

> Show the severity matrix for all projects.

If the Manager knows a project of the default instance that is visible to the AI, the side also suggests a second question, e.g.:

> Which rules cause the blocker and high security findings in SHOP?

If there is no answer or the assistant knows no projects:

- Was the client really restarted? Many clients load their servers only at start.
- Does the side show “set up”? If not, add it again.
- Is an instance set up and its token valid (see [Instances and tokens](instances.md))?
- Does the call appear in the “Log”? More causes are in [Troubleshooting](troubleshooting.md).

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
