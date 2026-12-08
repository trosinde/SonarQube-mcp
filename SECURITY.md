# Security policy

Please report vulnerabilities confidentially through
[GitHub Security Advisories](https://github.com/trosinde/SonarQube-mcp/security/advisories/new)
(“Report a vulnerability”). Please do not open a public issue.

Do not copy real tokens, server URLs or customer data into the report; placeholders are enough.

You will get an answer as soon as the maintainer has reviewed the report.

## Release signature

Releases are signed with the self-signed certificate `CN=SonarQube MCP Manager`. The public part is
`build/signing/SonarMcp.cer`; its thumbprint is added here when `build/Setup-Repository.ps1` has created it.
