# Installation

## Requirements

- Windows 10/11 (x64). No administrator rights: everything lives in your user profile.
- A SonarQube server, 9.9 or newer, Community Build or a commercial edition (see [versions](versions.md)).
- An MCP client: Claude Code, OpenCode (also in WSL2) or VS Code with Copilot.

## Get sonar-mcp.exe

Until the installer exists (change 5) build it yourself with the .NET 10 SDK:

```powershell
dotnet publish src/SonarMcp.Server -c Release -r win-x64 --self-contained -o "$env:LOCALAPPDATA\SonarMcp"
```

Your data (instances, encrypted tokens, permissions, logs) lives separately in
`%LOCALAPPDATA%\SonarMcpData\`; updating or removing the program folder does not touch it.

### Release signature

Released files are signed with the self-signed certificate `CN=SonarQube MCP Manager`
(SHA-1 thumbprint `8AE6D52B5B909AC061BC67092924475E3E601600`, public part in
`build/signing/SonarMcp.cer`). Check a download before you run it:

```powershell
(Get-AuthenticodeSignature .\sonar-mcp.exe).SignerCertificate.Thumbprint
```

## Register in your MCP client

First set up an instance ([Instances and tokens](instances.md)), then:

**Claude Code**

```powershell
claude mcp add sonarqube -- "%LOCALAPPDATA%\SonarMcp\sonar-mcp.exe" --stdio
```

**OpenCode in WSL2** (`opencode.json`):

```json
{ "mcp": { "sonarqube": { "type": "local", "command": ["/mnt/c/Users/<you>/AppData/Local/SonarMcp/sonar-mcp.exe", "--stdio"] } } }
```

**VS Code** (`.vscode/mcp.json`):

```json
{ "servers": { "sonarqube": { "type": "stdio", "command": "${env:LOCALAPPDATA}\\SonarMcp\\sonar-mcp.exe", "args": ["--stdio"] } } }
```

No token appears in any client configuration: the server reads it from its own encrypted store.

## Check

Ask your AI: *“List the SonarQube instances.”* The answer names each instance with version, edition
and token state.
`sonar-mcp.exe --version` prints the version of the server itself.
