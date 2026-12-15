# Installation

## Requirements

- Windows 10/11 (x64). No administrator rights: everything lives in your user profile.
- A SonarQube server, 9.9 or newer, Community Build or a commercial edition (see [versions](versions.md)).
- An MCP client: Claude Code, Claude Desktop, GitHub Copilot CLI, VS Code with GitHub Copilot or OpenCode 1.x or 2.x
  (also in WSL2, and OpenCode Desktop).

## Install

Download from the project's GitHub Releases:

| File | What |
|---|---|
| `SonarMcp-win-Setup.exe` | Setup for your user only, no admin rights. Installs to `%LOCALAPPDATA%\SonarMcp\current\`, adds a Start menu entry, starts SonarQube MCP Manager with Windows and keeps itself up to date. |
| `SonarMcp-<version>-portable.zip` | The same programs as a plain folder: unzip anywhere, no installation, no automatic updates. |
| `SonarMcp-Manual-<version>.pdf` | This manual. |
| `SHA256SUMS.txt` | Checksums of all files. |

Run the setup; the Manager opens with the setup wizard ([Manager](manager.md)). Both `SonarMcp.Manager.exe`
and `sonar-mcp.exe` are included.

### Updates

The installed Manager checks GitHub Releases at start and every six hours while it runs. A prerelease
installation (for example 1.3.0-rc.1) also gets newer prereleases, a regular one only regular releases; the footer shows “Update available (x.y.z)” and
**Install update …**. Before installing it asks, because running MCP servers are stopped for a moment: the AI
clients lose the SonarQube tools briefly and start them again on the next call. The Manager restarts
afterwards. The portable folder shows “Updates: off”. To use another feed (a folder or web server with the
Velopack release files) or to turn the check off, create `update.json` in the data folder:

```json
{ "source": "\\\\fileserver\\releases\\sonarmcp", "checkOnStart": true }
```

`"source": ""` turns updates off.

### Uninstall

Windows Settings → Apps → SonarQube MCP Manager → Uninstall. The program folder and the autostart entry are
removed. Your data folder stays.

### Build it yourself

With the .NET 10 SDK, into a folder of your choice (not `%LOCALAPPDATA%\SonarMcp`, which belongs to the setup):

```powershell
dotnet publish src/SonarMcp.Server -c Release -r win-x64 --self-contained -o "$env:USERPROFILE\Tools\SonarMcp"
dotnet publish src/SonarMcp.Manager -c Release -r win-x64 --self-contained -o "$env:USERPROFILE\Tools\SonarMcp"
```

Your data (instances, encrypted tokens, permissions, logs) lives separately in
`%LOCALAPPDATA%\SonarMcpData\`; updating or removing the program folder does not touch it.

### Release signature

Released files are signed with the self-signed certificate `CN=SonarQube MCP Manager`
(SHA-1 thumbprint `8AE6D52B5B909AC061BC67092924475E3E601600`, public part in
`build/signing/SonarMcp.cer`). Check a download before you run it:

```powershell
(Get-AuthenticodeSignature .\SonarMcp-win-Setup.exe).SignerCertificate.Thumbprint
```

## Register in your MCP client

The Manager's page **MCP clients** does this for you: *Copy prompt* and paste the setup prompt into the AI
client, which then changes its own configuration – or *Run*, *Write to config* or *Copy command* per client
(see [MCP clients](manager.md#mcp-clients)).

![MCP clients](images/clients.png)

By hand: first set up an instance
([Instances and tokens](instances.md)), then:

**Claude Code**

```powershell
claude mcp add --scope user sonarqube -- "$env:LOCALAPPDATA\SonarMcp\current\sonar-mcp.exe" --stdio
```

**GitHub Copilot CLI**

```powershell
copilot mcp add sonarqube -- "$env:LOCALAPPDATA\SonarMcp\current\sonar-mcp.exe" --stdio
```

**OpenCode 1.x in WSL2** (`~/.config/opencode/opencode.json`; on Windows `%USERPROFILE%\.config\opencode\opencode.json`
with the Windows path):

```json
{ "mcp": { "sonarqube": { "type": "local", "command": ["/mnt/c/Users/<you>/AppData/Local/SonarMcp/current/sonar-mcp.exe", "--stdio"], "enabled": true } } }
```

OpenCode 2.x keeps servers one level deeper: `"mcp": { "servers": { "sonarqube": … } }`.

**VS Code** (`.vscode/mcp.json`):

```json
{ "servers": { "sonarqube": { "type": "stdio", "command": "${env:LOCALAPPDATA}\\SonarMcp\\current\\sonar-mcp.exe", "args": ["--stdio"] } } }
```

No token appears in any client configuration: the server reads it from its own encrypted store.

## Check

Ask your AI: *“List the SonarQube instances.”* The answer names each instance with version, edition
and token state.
`sonar-mcp.exe --version` prints the version of the server itself.
