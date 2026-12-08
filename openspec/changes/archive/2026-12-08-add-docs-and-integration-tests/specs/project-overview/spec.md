## ADDED Requirements

### Requirement: Impact note
With the MQR model `sonar_overview` SHALL note that an issue with impacts in two categories counts in both rows; with the legacy model (one type per issue) the note SHALL be left out.

#### Scenario: Legacy server
- **WHEN** the instance runs SonarQube 9.9
- **THEN** the overview has no note about impacts in two categories
