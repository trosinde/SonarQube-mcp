## MODIFIED Requirements

### Requirement: Read only
Only the write code (`src/SonarMcp.Core/Sonar/SonarWriter.cs`, used by `sonar_comment`, `sonar_set_status` and the Undo in the Manager) SHALL call a writing endpoint (`add_comment`, `do_transition`, `bulk_change`) or a non-GET HTTP method; no other code SHALL, and `set_*` endpoints SHALL NOT be called at all. Dry runs, the connection test and all read tools SHALL send GET requests only. A test SHALL check the sources for this.

#### Scenario: Guard
- **WHEN** the tests run
- **THEN** `ReadOnlyGuardTests` finds writing calls only in `SonarWriter.cs` and no `set_*` endpoint anywhere in `src/`
