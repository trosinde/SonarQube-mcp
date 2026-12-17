# windows-packaging Specification

## Purpose
Per-user setup, updates and signed releases of SonarQube MCP Manager with the manual as PDF and screenshots of the real app.

## Requirements

### Requirement: Per-user setup
The release SHALL contain `SonarMcp-win-Setup.exe`, which installs SonarQube MCP Manager and `sonar-mcp.exe`
for the current user to `%LOCALAPPDATA%\SonarMcp\` without admin rights, adds a Start menu entry and turns
on "Start with Windows". Uninstalling SHALL remove the program folder and the Run entry and SHALL keep the
data folder `%LOCALAPPDATA%\SonarMcpData\`.
The Start menu entry and both executables SHALL show the SonarQube MCP icon.

#### Scenario: Uninstall keeps data
- **WHEN** the user uninstalls SonarQube MCP Manager
- **THEN** instances, tokens, permissions and logs are still in `%LOCALAPPDATA%\SonarMcpData\`

### Requirement: Updates
An installed Manager SHALL check for updates (GitHub Releases unless `update.json` names another source; `"source":
""` turns it off) and show the state in the footer. Installing an update SHALL need the user's confirmation, SHALL
stop running MCP servers first and SHALL be aborted with a message when a server does not exit. A portable or
developer copy SHALL show "Updates: off". The installed Manager SHALL check silently at start unless `update.json`
turns the check off.

#### Scenario: Update needs confirmation
- **WHEN** an update is available and the user declines the confirmation
- **THEN** nothing is downloaded or installed

#### Scenario: Server still running
- **WHEN** a server does not exit within 5 seconds
- **THEN** the update is aborted and the Manager says that MCP servers are still running

#### Scenario: Portable copy
- **WHEN** the Manager runs from the portable zip
- **THEN** the footer shows "Updates: off" and no update is offered

### Requirement: Update schedule and channel
The installed Manager SHALL check silently at start and every six hours while it runs, unless the update settings turn
the check off. A prerelease installation (version with `-`) SHALL also consider prereleases; a regular installation
SHALL NOT.

#### Scenario: Release while the Manager runs
- **WHEN** the Manager has been running for a day and a newer release appears
- **THEN** within six hours the footer shows that an update is available, and nothing is installed until the user confirms

#### Scenario: Release candidate follows release candidates
- **WHEN** 1.3.0-rc.1 is installed and 1.3.0-rc.2 is released
- **THEN** 1.3.0-rc.2 is offered; with 1.2.0 installed it is not

### Requirement: Portable zip
The release SHALL contain `SonarMcp-<version>-portable.zip` with the same signed executables and the manual,
without an updater.

#### Scenario: No updater in the zip
- **WHEN** the portable zip is unpacked
- **THEN** it contains no `Update.exe` and the Manager shows "Updates: off"

### Requirement: Signed release
Regular releases SHALL be signed with the release certificate; the build SHALL verify the signatures of the
setup, of every executable in the full package and in the portable zip, and SHALL fail naming the file when
one is unsigned, tampered or signed by another certificate. A regular release without certificate SHALL
fail; a prerelease MAY be unsigned. The PFX password SHALL never appear on a command line or in a log.

#### Scenario: Tampered executable stops build
- **WHEN** `sonar-mcp.exe` in the portable zip was changed after signing
- **THEN** the verification fails and names `sonar-mcp.exe`

#### Scenario: Signed build passes verification
- **WHEN** the release is built with the release certificate
- **THEN** the verification passes for the setup, the package and the zip

### Requirement: Release assets
A tag `v*.*.*` SHALL build and publish a GitHub release with the setup, the Velopack update files
(`*-full.nupkg`, `RELEASES`, `releases.win.json`, `assets.win.json`), the portable zip, the manual as
`SonarMcp-Manual-<version>.pdf` and `SHA256SUMS.txt`; a missing asset SHALL fail the release. A tag with a
suffix (`-rc.1`) SHALL be published as prerelease.

#### Scenario: Prerelease
- **WHEN** the tag `v1.0.0-rc.1` is pushed
- **THEN** a prerelease with all assets is published

### Requirement: Manual as PDF
The build SHALL turn `docs/manual` into one PDF: `README.md` as title page, the chapters in the order of its
links, a table of contents, embedded images, links between chapters as anchors and visible placeholders for
missing images.

#### Scenario: Missing screenshot
- **WHEN** a chapter references an image that does not exist
- **THEN** the PDF shows a placeholder with the file name and the build lists it

### Requirement: Screenshots of the real app
Screenshots in the manual SHALL be rendered from the real Manager views with placeholder data only
(`example.local` instances, "Max Muster", no real paths) by a tool that runs on Windows CI.

#### Scenario: No real profile path
- **WHEN** the screenshots are rendered on a runner
- **THEN** every path shows `C:\Users\max.muster` instead of the runner's profile
