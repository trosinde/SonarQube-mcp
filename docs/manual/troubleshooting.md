# Troubleshooting

Error messages name the instance and the cause. Tokens never appear in them.

| Message | Cause | Fix |
|---|---|---|
| Token for instance X rejected (401) – expired or revoked | Token expired, revoked or wrong | New token in SonarQube, then `sonar-mcp instance set-token X` (later: in the Manager) |
| No permission (403) on X … needs “Browse” | The token's user cannot browse the project | Grant Browse in SonarQube or hide the project |
| Not found (404) on X | Project, branch, rule or finding does not exist (any more) | Check the key; for branches the answer lists the existing ones |
| SonarQube (X) rejected the request (400). SonarQube says: … | Parameter not supported by this server | Report it with the SonarQube version (`instance test`) – the server should adapt |
| SonarQube (X) is rate limiting (429) | Too many requests on the server | Wait a minute; the server already retried once |
| SonarQube (X) did not answer within 30 s | Server slow or overloaded | Narrow the query (projects, severity); raise `timeoutSeconds` in `config.json` |
| SonarQube (X) not reachable | URL, proxy or VPN | Open the URL in a browser; check `instance list` |
| … does not look like SonarQube | The URL is not the SonarQube base URL | Use the base URL without `/projects` or `/dashboard` |
| No SonarQube instance configured | No instance yet | `sonar-mcp instance add NAME URL` |
| token missing | No token stored (or not readable for this Windows user) | `sonar-mcp instance set-token NAME` |
| no access – P is marked not visible | Project hidden | `sonar-mcp instance unhide NAME P` |
| SonarQube MCP Manager not running – approval not possible | Tool in Ask mode, Manager not started | Start the Manager or set the tool to Allowed |
| Denied by the user / No answer – denied | Approval denied or timed out | – |
| SonarQube returns at most 10,000 findings per query | Very many findings | Narrow with projects, category or severity |

## MCP clients

### OpenCode: entry on both levels

> ““sonarqube” is under “mcp” and under “mcp” → “servers” – keep one”

**Cause:** the OpenCode file has the entry `sonarqube` twice: directly under `mcp` (OpenCode 1.x) and under `mcp` → `servers` (OpenCode 2.x). The OpenCode side shows “check”.

**Fix:** keep the level of your OpenCode version (`opencode --version`) and delete the other entry, or “Copy prompt” and paste it into OpenCode.

### Copilot CLI not found

> “Copilot CLI (“copilot”) not found on PATH – copy the command or write the file.”

**Cause:** the command `copilot` is not on the search path (`PATH`).

**Fix:** “Write to config” writes the entry without the CLI; or “Copy command” and run it in a terminal where `copilot` works.

### Claude Code not found

> “Claude Code CLI (“claude”) not found. Copy the command and run it in a terminal.”

**Cause:** the command `claude` is not on the search path (`PATH`).

**Fix:** “Copy command” and run the command in a terminal where `claude` works.

### File faulty

**Cause:** the client's configuration file is not valid JSON, e.g. after editing it by hand. The side shows the line with the error.

**Fix:** correct the file; the Manager changes nothing until it can read it.

## Diagnostics

- `sonar-mcp.exe instance test NAME` checks URL, token and rights in one step.
- The audit log (`%LOCALAPPDATA%\SonarMcpData\logs\`) shows every call with its result.
- Diagnostics of the server go to stderr, never to stdout (which belongs to the MCP protocol); your
  MCP client's log shows them.
