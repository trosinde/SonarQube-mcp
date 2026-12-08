# project-overview Specification

## Purpose
Shows open findings per project and branch as a severity × category matrix and lists branches and pull requests.

## Requirements

### Requirement: Severity matrix
`sonar_overview` SHALL return per project the matrix severity × category of open findings with totals per category and the analysis date, plus the total matrix over all selected projects, with `severityModel` and the severities in fixed order (most severe first). Zero cells SHALL be left out. The matrix of a project SHALL cost one facet-only search per category without transferring findings.

#### Scenario: Overview
- **WHEN** SHOP has two Security × BLOCKER findings and OPS one
- **THEN** the total shows Security BLOCKER 3 and the summary line names "Security × BLOCKER 3"

#### Scenario: Not analysed
- **WHEN** a project has no analysis
- **THEN** it appears with the note "not analysed yet" and no search is sent for it

### Requirement: Impact note
With the MQR model `sonar_overview` SHALL note that an issue with impacts in two categories counts in both rows; with the legacy model (one type per issue) the note SHALL be left out.

#### Scenario: Legacy server
- **WHEN** the instance runs SonarQube 9.9
- **THEN** the overview has no note about impacts in two categories

### Requirement: Project selection
Without `projects` all projects the token can browse SHALL be used. Entries SHALL match project keys or names case-insensitively; a single entry that matches none exactly SHALL be used as search text. Unknown projects SHALL be answered with known project keys.

#### Scenario: Search text
- **WHEN** `projects="shop"` is given
- **THEN** only SHOP is evaluated

### Requirement: Branches and pull requests
All read tools SHALL accept `branch` or `pullRequest` (not both); without them the main branch SHALL be used and the answer SHALL name the evaluated branch. `sonar_overview` SHALL accept `branches` = main (default), all (matrix per branch, newest first, at most 20 per project, configurable) or a list of names. An unknown branch SHALL be answered with the list of the project's branches.

#### Scenario: Unknown branch
- **WHEN** `sonar_overview` is called for SHOP with `branch="nope"`
- **THEN** the error is "Branch “nope” not found in SHOP. Branches: main, develop."

### Requirement: Branch list
`sonar_list_branches` SHALL return per project the number of branches, the main branch and per branch name, last analysis, quality gate status and whether it is kept from automatic deletion; with `includePullRequests` also pull requests with source and target branch.

#### Scenario: Pull requests
- **WHEN** `includePullRequests` is true for SHOP
- **THEN** pull request 17 appears with branch "feature/checkout" and base "main"
