# Tasks

## 1. Writer and write guard

- [x] 1.1 Add `Sonar/SonarWriter.cs` with `AddCommentAsync`, `DoTransitionAsync` and `BulkChangeAsync` (form posts, ≤ 500 keys, `sendNotifications=false`, no retry after a POST timeout); verify with new `SonarWriterTests` against a stub handler (request body, chunking, no second POST on timeout, errors through `SecretScrubber`)
- [x] 1.2 Turn `ReadOnlyGuardTests` into the write guard: writing words allowed only in `SonarWriter.cs`, `api/issues/set_` forbidden everywhere; verify the guard test passes and fails on a planted POST in another file
- [x] 1.3 Add the transition mapping to `ServerCapabilities` (accept ≥ 10.4, wontfix before, falsepositive, reopen); verify with cases in `CapabilityTests`

## 2. Settings, rights and permissions

- [x] 2.1 Add `ServerSettings.MaxWriteFindings` (1000) and `PreviewMinutes` (15) with defaults when missing; verify a round trip in `InstanceStoreTests`
- [x] 2.2 Add `Instance.ProjectRights` (Read/Write yes/no/n/a/? with `CheckedAt`) and the rights check in `ConnectionTester` (`ps=1`, `additionalFields=transitions`, 4 in parallel); verify with `FakeSonar` cases for each value
- [x] 2.3 Feed rights into `PermissionEvaluator` (Read no blocks all, Write no blocks Status only, write groups default to Blocked); verify in `PermissionTests`
- [x] 2.4 Add `sonar-mcp instance write NAME PROJECT on|off`; verify in `InstanceCommandTests` and document it in `docs/manual/instances.md`

## 3. Previews, jobs and write tools

- [x] 3.1 Add `Writes/PreviewStore` (ID `p-` + 8 hex, TTL, single use); verify expiry and reuse refusal in new `PreviewStoreTests`
- [x] 3.2 Add `Writes/JobStore` (`jobs\<jobId>.json`, atomic, no comment text, 30-day cleanup); verify in new `JobStoreTests`, including that the comment text is absent from the file
- [x] 3.3 Add `Tools/WriteTools.cs` with `sonar_comment` and `sonar_set_status`: selection by keys or filter, dry run answer shape, limit check, comment prefix; register both in `ToolCatalog`; verify dry runs in new `WriteToolTests` with `FakeSonar`
- [x] 3.4 Implement execute: refuse mixed arguments, re-read, skip changed/missing/not-allowed findings, write, re-read, done/skipped/failed; verify each `finding-write` scenario in `WriteToolTests`
- [x] 3.5 Extend `ToolExecutor`: approval only on execute, `ApprovalRequest` write details, `AuditRecord` step/preview/job/counts; verify in `ExecutorTests` that a dry run asks nothing and the audit line holds no comment text
- [x] 3.6 Document both tools in `docs/manual/tools.md` and the permissions in `docs/manual/permissions.md`; verify the examples match the answers in `WriteToolTests`

## 4. Simulator and end-to-end

- [x] 4.1 Add POST `add_comment`, `do_transition`, `bulk_change` to `SonarSimulator` with remembered writes, `/_sim/writes` and 403 for tokens without the right; verify with `curl` against a running simulator and in `SimulatorEndToEndTests`
- [x] 4.2 Add end-to-end write tests (dry run, approval stub, execute, overwrite protection, limit, 403); verify `dotnet run --project tests/SonarMcp.IntegrationTests` passes

## 5. Manager

- [x] 5.1 Show write details in the approval view model (action, count on the Allow button, first findings, comment, changed-since note); verify in `ManagerTests`
- [x] 5.2 Add rights and effective columns for the write groups to the permissions tree and `MaxWriteFindings` to the page; verify in `ManagerTests` (write groups editable per project, `?` before a check)
- [x] 5.3 Show jobs in the log with done/skipped/failed and Undo (own dry run, confirmation, reopen via `SonarWriter`, `UndoneBy`); verify in `ManagerTests` with `FakeSonar`
- [x] 5.4 Build the WPF views per the Phase 2 UI proposal (approval window, permissions page, log); verify `dotnet build SonarMcp.sln` on Windows and new screenshots via `tools/Screenshots`
- [x] 5.5 Update `docs/manual/manager.md` and the README for writing and Undo; verify the screenshots referenced exist

## 6. Integration checks

- [x] 6.1 Run `dotnet build SonarMcp.sln`, `dotnet run --project tests/SonarMcp.Tests`, the integration tests, `openspec validate --all --strict` and `python3 build/check-licenses.py SonarMcp.sln`; all pass

## Workflow follow-up

- Run `RealServerTests` with writing against the SonarQube container (`integration.yml`) before release.
- Archive the change after review and a Windows check.
