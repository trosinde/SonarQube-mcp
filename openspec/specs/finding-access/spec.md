# finding-access Specification

## Purpose
Gives the AI the kinds of defects as numbers and the findings of one rule or one finding with code and rule text.

## Requirements

### Requirement: Findings by rule
`sonar_findings_by_rule` SHALL return per rule key, name, category, severity, count in total and per project and the number of affected files, sorted by severity, then count, filtered by `projects`, `category` and `severity` (several values each). It SHALL transfer no single finding. At most `limit` rules (default 50) SHALL be listed; the number of omitted rules SHALL be given.

#### Scenario: Grouping
- **WHEN** `java:S2077` has four open findings in three files (three in SHOP, one in OPS)
- **THEN** it is listed first with count 4, files 3 and projects SHOP 3, OPS 1

### Requirement: File counts
The summary of `sonar_findings_by_rule` SHALL count distinct files over all rules. Because SonarQube answers the file facet only with a project filter, the projects SHALL be named when they fit into one request (at most 50); otherwise the file counts SHALL be left out with a note.

#### Scenario: Distinct files
- **WHEN** `src/Db.java` has findings of two rules
- **THEN** the summary counts it once

#### Scenario: Many projects
- **WHEN** no projects are given and the token can browse more than 50 projects
- **THEN** no request with the file facet is sent, the rules have no file counts and a note asks for `projects`

### Requirement: Bulk analysis of one rule
`sonar_analyze_rule` SHALL return the rule description once (page 1) and then the findings of the rule as one package: project, file, line, severity, message and the code around each finding (`contextLines`, default 5, max 20). Findings in the same file SHALL be grouped and share one code excerpt fetched with one request per file; finding lines SHALL be marked with ">".

#### Scenario: One request per file
- **WHEN** two findings of the rule are in `src/Db.java`
- **THEN** the answer has one entry for the file with both findings and one source request is sent for it

### Requirement: Size budget
`sonar_analyze_rule` answers SHALL be paged by a fixed size budget (default 60,000 characters) and SHALL say how many findings follow. When SonarQube's limit of 10,000 results per query is reached the answer SHALL say so.

#### Scenario: Paging
- **WHEN** the findings exceed the budget
- **THEN** every page reports `remaining`, all pages together contain every finding once, and a page beyond the last is refused with the number of pages

### Requirement: Single finding
`sonar_get_finding` SHALL return one finding with code (`contextLines` default 10, max 50), rule description, status, impacts, possible transitions, comments and change history. A finding of a hidden or blocked project SHALL be refused before code is fetched.

#### Scenario: Details
- **WHEN** `sonar_get_finding` is called for AX1
- **THEN** the answer contains its comment, the change "status: OPEN → CONFIRMED" and the marked code line
