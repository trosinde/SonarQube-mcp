## MODIFIED Requirements

### Requirement: Defaults and groups
The groups SHALL be System (`sonar_list_instances`, `ping`; always Allowed, not configurable), Overview (`sonar_overview`, `sonar_list_branches`; Allowed), Findings (`sonar_findings_by_rule`, `sonar_analyze_rule`, `sonar_get_finding`; Allowed), Comments (`sonar_comment`; Ask) and Status (`sonar_set_status`; Ask). A group missing in a saved configuration SHALL get its default. New projects SHALL start with the write switch off; the write switch and the token's rights restrict Comments and Status as specified in `write-rights`.

#### Scenario: Fresh install
- **WHEN** no permission file exists
- **THEN** all read tools run without approval

#### Scenario: Write tools need approval by default
- **WHEN** no permission file exists and the write switch of SHOP is on
- **THEN** `sonar_set_status` for SHOP asks for approval in the Manager before anything is written
