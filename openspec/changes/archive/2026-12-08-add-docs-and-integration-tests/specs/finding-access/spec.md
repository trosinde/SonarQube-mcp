## ADDED Requirements

### Requirement: File counts
The summary of `sonar_findings_by_rule` SHALL count distinct files over all rules. Because SonarQube answers the file facet only with a project filter, the projects SHALL be named when they fit into one request (at most 50); otherwise the file counts SHALL be left out with a note.

#### Scenario: Distinct files
- **WHEN** `src/Db.java` has findings of two rules
- **THEN** the summary counts it once

#### Scenario: Many projects
- **WHEN** no projects are given and the token can browse more than 50 projects
- **THEN** no request with the file facet is sent, the rules have no file counts and a note asks for `projects`
