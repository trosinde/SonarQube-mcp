# tool-permissions Specification

## Purpose
Lets the user control which SonarQube tools an AI client may run, per tool group, tool, instance and project.

## Requirements

### Requirement: Permission modes and levels
Modes "Allowed", "Ask" and "Blocked" SHALL be settable on the levels Group, Tool, Instance and Project; on Instance and Project per group or per tool. The deepest level with a value SHALL apply in this order: project+tool, project+group, instance+tool, instance+group, tool, group, default.

#### Scenario: Project overrides a global block
- **WHEN** group Overview is "Blocked" and project SHOP sets "Allowed" for it
- **THEN** `sonar_overview` stays in the tool list and covers only SHOP

### Requirement: Defaults and groups
The groups SHALL be System (`sonar_list_instances`, `ping`; always Allowed, not configurable), Overview (`sonar_overview`, `sonar_list_branches`; Allowed), Findings (`sonar_findings_by_rule`, `sonar_analyze_rule`, `sonar_get_finding`; Allowed), Comments and Status (Phase 2; Ask). A group missing in a saved configuration SHALL get its default. New projects SHALL start with the write switch off.

#### Scenario: Fresh install
- **WHEN** no permission file exists
- **THEN** all read tools run without approval

### Requirement: Visibility
A project marked not visible SHALL reject every call with "no access" and SHALL be left out of answers that cover all projects.

#### Scenario: Hidden project
- **WHEN** OPS is hidden and `sonar_overview` is called with `projects=["OPS"]`
- **THEN** the call fails with a text starting "no access" and nothing is sent for OPS

### Requirement: Filtered tool list
Tools blocked on every instance SHALL be left out of `tools/list`; tools blocked only on some instances or projects SHALL name them in their description. Every change of the visible list SHALL send `notifications/tools/list_changed`. The `instance` parameter SHALL list the configured instances and `severity` the values the detected instances know.

#### Scenario: Blocked tool
- **WHEN** `sonar_get_finding` is "Blocked" globally
- **THEN** it is missing in `tools/list`, a call returns "Tool blocked." and nothing is sent to SonarQube

### Requirement: Per-project decision in multi-project calls
For a call that covers several projects, Blocked projects SHALL drop out and be named in the answer's notes; if no project remains the call SHALL fail without further requests.

#### Scenario: One project blocked
- **WHEN** Overview is "Blocked" for OPS and `sonar_overview` runs for all projects
- **THEN** the answer omits OPS and notes "OPS: Blocked for OPS"
