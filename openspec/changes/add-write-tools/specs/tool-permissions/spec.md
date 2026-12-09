## MODIFIED Requirements

### Requirement: Defaults and groups
The groups SHALL be System (`sonar_list_instances`, `ping`; always Allowed, not configurable), Overview (`sonar_overview`, `sonar_list_branches`; Allowed), Findings (`sonar_findings_by_rule`, `sonar_analyze_rule`, `sonar_get_finding`; Allowed), Comments (`sonar_comment`; Blocked) and Status (`sonar_set_status`; Blocked). A group missing in a saved configuration SHALL get its default. Writing SHALL be switched on actively by setting Comments or Status to Allowed or Ask on a group, instance or project; the token's rights restrict them as specified in `write-rights`.

#### Scenario: Fresh install
- **WHEN** no permission file exists
- **THEN** all read tools run without approval

#### Scenario: Writing is off by default
- **WHEN** no permission file exists
- **THEN** `sonar_comment` and `sonar_set_status` are not offered and nothing can be written

#### Scenario: Writing switched on for one project
- **WHEN** Status is set to "Ask" for project SHOP only
- **THEN** `sonar_set_status` is offered, asks for approval for SHOP and is refused for every other project
