## ADDED Requirements

### Requirement: Write switch per project
Every project SHALL have a write switch, stored per instance. New projects, and projects found by a new
connection test, SHALL start with the switch off. With the switch off the tools of the groups Comments and
Status SHALL be Blocked for that project with the reason "Blocked for <project> (write switch off)",
whatever mode the hierarchy gives. The switch SHALL be set on "Tools & permissions" and with
`sonar-mcp instance write NAME PROJECT on|off`.

#### Scenario: No switch on
- **WHEN** no project of PROD has the write switch on
- **THEN** `sonar_comment` and `sonar_set_status` are not offered for PROD and a call is refused with "Blocked: no project of PROD has the write switch on …"

#### Scenario: Switch off
- **WHEN** group Status is "Allowed" and the write switch of SHOP is off
- **THEN** `sonar_set_status` for SHOP is refused with "Blocked for SHOP (write switch off)" and nothing is sent

### Requirement: Effective rights from the connection test
The connection test SHALL determine per project Read and Write with the values `yes`, `no`, `n/a` (no open finding to check) or `?` (not checked yet) and SHALL store them per instance with the time of the test. It SHALL use GET requests only.

#### Scenario: Not tested
- **WHEN** a project was added after the last connection test
- **THEN** its rights show `?` and restrict nothing

### Requirement: How Write is checked
Read SHALL be `yes` when the token can browse the project. Write SHALL be read from the transitions SonarQube returns for one open finding of the project (`ps=1`, `additionalFields=transitions`): `yes` when they contain `accept`, `wontfix` or `falsepositive`, otherwise `no`.

#### Scenario: Browse only
- **WHEN** the token has Browse but not Administer Issues on OPS and OPS has open findings
- **THEN** the connection test stores Read `yes` and Write `no` for OPS

### Requirement: Rights restrict write tools
Read `no` SHALL block every tool for the project. Write `no` SHALL block `sonar_set_status` for the project
with "Blocked for <project> (token may not change the status – Administer Issues missing)"; `sonar_comment`
SHALL stay allowed because commenting needs Browse only. `n/a` and `?` SHALL NOT restrict; SonarQube decides.
A mode SHALL only restrict rights, never extend them.

#### Scenario: Comment with read-only token
- **WHEN** OPS has Write `no`, its write switch is on and Comments is "Allowed"
- **THEN** `sonar_comment` for OPS runs and `sonar_set_status` for OPS is blocked

### Requirement: Rights on the permissions page
"Tools & permissions" SHALL show for the groups Comments and Status per project the mode, the write switch,
the token right (write, read only, no access, unknown) and the effective result (e.g. "Ask", "Blocked ·
switch off", "Blocked · no right"). It SHALL show the setting "Max findings per job".

#### Scenario: Effective column
- **WHEN** LEGACY has the write switch off and Status is "Ask"
- **THEN** the Status row of LEGACY shows "Blocked · switch off"
