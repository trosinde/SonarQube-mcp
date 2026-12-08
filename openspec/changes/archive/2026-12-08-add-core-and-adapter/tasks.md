# Tasks

## 1. Solution

- [x] 1.1 `SonarMcp.sln`, `Directory.Build.props` (net10.0, nullable, warnings as errors), `Directory.Packages.props`, Core, Server (`sonar-mcp`), tests; verify `dotnet build SonarMcp.sln`
- [x] 1.2 `CLAUDE.md`, `.gitignore`, `README.md`, `docs/developer.md`; verify review

## 2. Instances and tokens

- [x] 2.1 Instance model, URL validation (HTTPS, HTTP only with `--allow-http`), single default, unique names; verify `InstanceStoreTests`
- [x] 2.2 DPAPI protector, environment fallback, token never in `instances.json`; verify `InstanceStoreTests.Token_is_stored_encrypted_and_never_in_instances_json`
- [x] 2.3 CLI `sonar-mcp instance list|add|set-token|test|hide|unhide|remove`; verify `InstanceCommandTests`
- [x] 2.4 Version and edition detection, capabilities; verify `CapabilityTests`, `SonarClientContractTests.Detection_*`

## 3. MCP adapter

- [x] 3.1 Stdio host with the MCP SDK, stderr-only diagnostics; verify `ServerProtocolTests`
- [x] 3.2 Instance selection (default, case-insensitive, unknown → list); verify `ExecutorTests.Unknown_instance_lists_configured_ones`
- [x] 3.3 Tool list with instance names and severities in the schema, `list_changed` on file changes; verify `ExecutorTests.Tool_list_names_instances_and_their_severities`

## 4. Permissions, approvals, log

- [x] 4.1 Modes and levels; verify `PermissionTests.Deepest_level_wins`
- [x] 4.2 Ask → approval over the pipe, Manager missing → denied at once; verify `PermissionTests.Ask_*`
- [x] 4.3 Audit log with metadata only; verify `ExecutorTests.Audit_record_has_metadata_only`
