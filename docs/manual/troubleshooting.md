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

## Diagnostics

- `sonar-mcp.exe instance test NAME` checks URL, token and rights in one step.
- The audit log (`%LOCALAPPDATA%\SonarMcpData\logs\`) shows every call with its result.
- Diagnostics of the server go to stderr, never to stdout (which belongs to the MCP protocol); your
  MCP client's log shows them.
