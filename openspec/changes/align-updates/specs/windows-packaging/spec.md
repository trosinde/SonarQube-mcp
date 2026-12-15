## MODIFIED Requirements

### Requirement: Updates
An installed Manager SHALL check for updates (GitHub Releases unless `update.json` names another
source; `"source": ""` turns it off) and show the state in the footer. Installing an update SHALL need the
user's confirmation, SHALL stop running MCP servers first and SHALL be aborted with a message when a server
does not exit. A portable or developer copy SHALL show "Updates: off". A prerelease installation (version with `-`) SHALL also consider prereleases; a regular installation SHALL
NOT. The installed Manager SHALL check silently at start and every six hours while it runs, unless `update.json` turns
the check off.

#### Scenario: Update needs confirmation
- **WHEN** an update is available and the user declines the confirmation
- **THEN** nothing is downloaded or installed

#### Scenario: Server still running
- **WHEN** a server does not exit within 5 seconds
- **THEN** the update is aborted and the Manager says that MCP servers are still running

#### Scenario: Release while the Manager runs
- **WHEN** the Manager has been running for a day and a newer release appears
- **THEN** within six hours the footer shows that an update is available, and nothing is installed until the user confirms

#### Scenario: Release candidate follows release candidates
- **WHEN** 1.3.0-rc.1 is installed and 1.3.0-rc.2 is released
- **THEN** 1.3.0-rc.2 is offered; with 1.2.0 installed it is not

#### Scenario: Portable copy
- **WHEN** the Manager runs from the portable zip
- **THEN** the footer shows "Updates: off" and no update is offered
