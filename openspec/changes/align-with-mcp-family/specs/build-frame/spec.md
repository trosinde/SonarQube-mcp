## ADDED Requirements

### Requirement: Build frame like the MCP family
The repository SHALL use the build frame of Outlook MCP and Intranet MCP: SDK 10.0.403 with the
Microsoft.Testing.Platform runner in `global.json` and the solution file `SonarMcp.slnx` instead of `SonarMcp.sln`.

#### Scenario: Tests through dotnet test
- **WHEN** the owner runs `dotnet test --solution SonarMcp.slnx -c Release`
- **THEN** the unit, contract and simulator end-to-end tests run through Microsoft.Testing.Platform with the same
  result as `dotnet run --project tests/SonarMcp.Tests` and `dotnet run --project tests/SonarMcp.IntegrationTests`

### Requirement: Analyzer and build settings like the family
`Directory.Build.props` SHALL set `AnalysisLevel` latest-recommended, `EnforceCodeStyleInBuild`, warnings as errors,
`Deterministic`, `EnableWindowsTargeting`, `SatelliteResourceLanguages` en and the local version `0.0.0-dev`;
`.editorconfig` and `.gitattributes` SHALL match the family. A rule SHALL be suppressed only in `.editorconfig`,
with a reason.

#### Scenario: Analyzer finding breaks the build
- **WHEN** a pull request adds an unused `using`
- **THEN** `Build and test (Windows)` fails with IDE0005

### Requirement: CI checks like the family
`ci.yml` SHALL run the jobs `Build and test (Windows)`, `OpenSpec validate` and `Core tests (Linux) and licences`.
The Windows job SHALL restore, build (Release, warnings as errors) and test `SonarMcp.slnx` through
`dotnet test --solution` with trx results, and SHALL name failed tests as annotations. The Linux job SHALL build with
`EnableWindowsTargeting`, run the tests that need no Windows and run `build/check-licenses.py SonarMcp.slnx`, which
fails on any GPL or AGPL dependency.

#### Scenario: Pull request with a failing test
- **WHEN** a pull request makes a test in `tests/SonarMcp.Tests` fail
- **THEN** `Build and test (Windows)` fails and names the failed test as annotation

#### Scenario: GPL package added
- **WHEN** a pull request adds a package under GPL
- **THEN** `Core tests (Linux) and licences` fails and names the package

#### Scenario: Pull request without solution
- **WHEN** a pull request deletes or renames `SonarMcp.slnx`
- **THEN** `Build and test (Windows)` fails with "SonarMcp.slnx not found"

### Requirement: Coverage gate
The Windows job SHALL measure line coverage of `SonarMcp.Core` with `build/coverage-gate.ps1` and fail below the
minimum set in `ci.yml` (target 80 %; a lower start value only as measured and stated in the pull request).

#### Scenario: Coverage drops
- **WHEN** a pull request lowers Core coverage below the minimum
- **THEN** `Build and test (Windows)` fails and prints the measured value

### Requirement: Manual builds in CI
The Windows job SHALL build `docs/manual/` to HTML with `build/Build-Manual.ps1 -SkipPdf` on every push and pull
request and upload it as artifact `manual-html`. The PDF stays in the release build.

#### Scenario: Manual chapter added
- **WHEN** a pull request adds a chapter to `docs/manual/`
- **THEN** the artifact `manual-html` of that run contains it

### Requirement: Process model stays
The server SHALL keep the standard model of the family (decision 0009 in Intranet MCP): every client starts its own
`sonar-mcp.exe`, which calls SonarQube itself; the Manager manages instances, tokens and permissions and answers
approvals over the pipe. Aligning SHALL NOT introduce a stdio bridge.

#### Scenario: Manager closed
- **WHEN** the Manager is not running and a client calls an Allowed read tool
- **THEN** the call still succeeds, as today
