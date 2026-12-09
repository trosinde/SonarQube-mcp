## ADDED Requirements

### Requirement: Approval for writes
For `sonar_comment` and `sonar_set_status` the approval SHALL be asked when the write is executed, not for a dry run. The title SHALL read "<client> wants to <action> <n> findings in <project>" ("comment on" for comments, "in <n> projects" for several projects).

#### Scenario: Dry run needs no approval
- **WHEN** Status is "Ask" and the AI makes a dry run
- **THEN** no approval window opens and the dry run answers at once

### Requirement: Write approval content
A write approval SHALL carry the action, the number of findings, the projects, the branch, the rule (when one rule), the preview ID with the time of the dry run and how many findings changed since, the comment text and the first 10 findings (key, file, line, severity, status). The window SHALL show all of it and name action and count on the Allow button.

#### Scenario: Bulk accept
- **WHEN** Claude Code executes a preview of 19 findings in SHOP with `action=accept` in mode "Ask"
- **THEN** the Manager shows "Claude Code wants to accept 19 findings in SHOP" with the comment, the preview ID, 10 findings and the button "Allow – accept 19"

### Requirement: Comment text stays private
The comment text SHALL travel only over the pipe to the Manager and SHALL NOT be logged or stored by the server or the Manager.

#### Scenario: Not in the log
- **WHEN** a write with a comment was approved
- **THEN** neither the audit log, the job file nor a Manager file contains the comment text

