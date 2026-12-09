# Instances and tokens

An **instance** is one SonarQube server (for example `PROD` and `TEST`). One instance is the default;
tools take an optional `instance` parameter for the others.

The easiest way is the Manager: the setup wizard at the first start, later the page
**Instances & tokens** ([Manager](manager.md)). The command line below does the same.

![Instances and tokens](images/instances.png)

## Which token

Create a **user token** in SonarQube under *My Account → Security*:

- Type *User token* (not a project or global analysis token).
- Give it an expiry date and use it only for this server.
- The token's user needs **Browse** on every project the AI may read. Projects without Browse do
  not exist for the server.
- For Phase 2 (comment, change status) the user additionally needs **Administer Issues**.

## Commands

The token is read from the input (one line) and stored encrypted for your Windows user (DPAPI). It is
never printed.

| Command | Effect |
|---|---|
| `sonar-mcp instance add NAME URL [--default] [--allow-http] [--expires yyyy-mm-dd]` | Adds an instance and asks for its token. The first instance becomes the default. `http://` needs `--allow-http`. |
| `sonar-mcp instance set-token NAME` | Replaces the token (after expiry or revocation). |
| `sonar-mcp instance test NAME` | Checks URL and token; shows version, edition, severity model, the number of projects the token can browse and per project whether the token may change the status (stored as Read/Write rights). |
| `sonar-mcp instance list` | All instances with detected version and token state. |
| `sonar-mcp instance hide NAME PROJECT` / `unhide` | Makes a project invisible to the AI (or visible again). |
| `sonar-mcp instance write NAME PROJECT on\|off` | Turns the write switch of a project on or off. With the switch off, `sonar_comment` and `sonar_set_status` are blocked for the project; new projects start with the switch off. |
| `sonar-mcp instance remove NAME` | Removes the instance and its token. |

Example:

```powershell
sonar-mcp.exe instance add PROD https://sonar.example.local --expires 2027-06-30
sonar-mcp.exe instance test PROD
```

```text
PROD: SonarQube 10.8.0.100206, edition enterprise
Severity model: mqr – BLOCKER, HIGH, MEDIUM, LOW, INFO
Accept transition: accept · Applications: yes · Portfolios: yes
Projects the token can browse: 42
```

## Hidden projects

A hidden project is filtered out of every answer and every project search; asking for it by key gives
“no access – … is marked not visible”. Use it for projects the AI should never see, independent of what
the token could read.

## Data folder

`%LOCALAPPDATA%\SonarMcpData\` (override with `SONARMCP_DATA`, for example for a portable setup):

| File | Contents |
|---|---|
| `instances.json` | Instances, detected version and edition, hidden projects – no secrets |
| `secrets\<id>.bin` | The token, DPAPI-encrypted for your Windows user |
| `permissions.json` | Allowed / Ask / Blocked ([Permissions](permissions.md)) |
| `config.json` | Optional limits (below) |
| `logs\audit-YYYYMMDD.jsonl` | Audit log, 30 days |
| `cache\rules\` | Rule texts, 24 hours |

## config.json

All values are optional:

```json
{
  "matrixCacheMinutes": 5,
  "ruleCacheHours": 24,
  "maxParallelRequests": 4,
  "timeoutSeconds": 30,
  "pageBudgetChars": 60000,
  "maxBranchesPerProject": 20,
  "maxRules": 50
}
```

## Outside Windows

On Linux and macOS (tests, containers) tokens are not stored; the server reads them from the
environment variable `SONARMCP_TOKEN_<NAME>` (name in capitals, other characters as `_`).
