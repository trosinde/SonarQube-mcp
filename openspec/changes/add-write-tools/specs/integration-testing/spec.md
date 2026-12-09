## MODIFIED Requirements

### Requirement: SonarQube simulator
The repository SHALL contain a simulator of the SonarQube Web API (`tests/SonarSimulator`) that serves the GET endpoints the server uses with fixed sample data, without Docker, and the write endpoints `api/issues/add_comment`, `api/issues/do_transition` and `api/issues/bulk_change` as POST. It SHALL remember writes (comments, status, `updateDate`) for later reads, SHALL check transitions against the token's rights and the version, and SHALL list the received writes on `/_sim/writes`. It SHALL be configurable in version, edition, token rights (Browse, Administer Issues, no access to a project, expired) and number of findings, and SHALL reject parameters the simulated version does not know with 400.

#### Scenario: Old version
- **WHEN** the simulator runs as 9.9 and a request contains `issueStatuses`
- **THEN** it answers 400 naming the unknown parameter

#### Scenario: Transition without right
- **WHEN** a Browse-only token sends `do_transition` with `accept`
- **THEN** the simulator answers 403 and the finding keeps its status

## ADDED Requirements

### Requirement: End-to-end write tests
The end-to-end tests SHALL cover over stdio: dry run and execute with `previewId` in modes Allowed and Ask (with a fake Manager on the pipe), a single comment, an expired preview, the limit, a finding changed between dry run and execute, a Browse-only token, SonarQube 9.9 (`wontfix`) and a project where writing is Blocked. `RealServerTests` SHALL write only to findings of the test project in the throw-away container.

#### Scenario: Nothing written before execute
- **WHEN** an end-to-end test makes a dry run
- **THEN** `/_sim/writes` is empty, and after executing the preview it lists one `bulk_change`
