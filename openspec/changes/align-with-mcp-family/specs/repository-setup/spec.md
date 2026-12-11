## ADDED Requirements

### Requirement: Desired repository settings as code
`build/RepositoryState.ps1` SHALL hold the desired settings of `trosinde/SonarQube-mcp`, equal to the other MCP
servers: public; squash merge only with pull request title and body as commit message; delete branch after merge;
issues on; wiki, projects and discussions off.

#### Scenario: Squash commit message
- **WHEN** the setup has run
- **THEN** `gh api repos/trosinde/SonarQube-mcp` returns `squash_merge_commit_title: PR_TITLE` and
  `squash_merge_commit_message: PR_BODY`

### Requirement: Desired security and Actions settings as code
`build/RepositoryState.ps1` SHALL enable Dependabot security updates, secret scanning with push protection and
private vulnerability reporting, and SHALL set Actions to enabled, read-only default token, no pull request
approval by workflows and approval for first-time contributors.

#### Scenario: Workflow token after setup
- **WHEN** the setup has run
- **THEN** `actions/permissions/workflow` returns `default_workflow_permissions: read`

### Requirement: Ruleset main protection as code
`build/RepositoryState.ps1` SHALL define one active ruleset `main protection` on the default branch: no deletion,
no force push, a pull request without approval (single maintainer) with resolved threads and squash only, and the
required checks `Build and test (Windows)` and `OpenSpec validate` from the GitHub Actions app on an up-to-date
branch. Only the admin role MAY bypass it, in mode `pull_request`.

#### Scenario: Required checks exist in CI
- **WHEN** `build/RepositoryState.ps1` lists a required check
- **THEN** `.github/workflows/ci.yml` has a job with exactly that name

### Requirement: Setup applies and reports
`build/Setup-Repository.ps1` SHALL apply the desired state idempotently with the owner's `gh`, support `-WhatIf`
(no write request), and end with the audit. `build/Test-RepositorySetup.ps1` SHALL perform the audit read-only:
one line per setting with `OK` or `DIFF <name> expected=<value> actual=<value>`, a summary, exit code 0 when
everything matches and 1 otherwise.

#### Scenario: Dry run changes nothing
- **WHEN** the owner runs `./build/Setup-Repository.ps1 -WhatIf`
- **THEN** the script prints what it would change and sends no write request to GitHub

#### Scenario: Audit detects a manual change
- **WHEN** someone enables merge commits in the GitHub UI and the audit runs
- **THEN** the line for `repo.allow_merge_commit` reads `DIFF` with `expected=false actual=true` and the exit code is 1

### Requirement: Existing signing certificate is reused
If both secrets `SIGNING_PFX_BASE64` and `SIGNING_PFX_PASSWORD` are set and `build/signing/SonarMcp.cer` is valid,
the setup script SHALL change neither secrets nor certificate unless the owner passes `-RenewCertificate`. A new
certificate `CN=SonarQube MCP Manager` (RSA 3072, SHA-256, 3 years) SHALL be built in memory only, reach the secrets
only through stdin of `gh secret set`, and leave no private key, PFX file or password on disk.

#### Scenario: Second run keeps the certificate
- **WHEN** the setup script runs without `-RenewCertificate` and both secrets exist
- **THEN** it prints `Signing certificate: reused 8AE6D52B5B909AC061BC67092924475E3E601600` and changes no secret

### Requirement: Setup command for a local session
The command `/setup-repository` SHALL exist in `.claude/commands/` like in Intranet MCP: it checks `pwsh`, `gh auth`
and admin rights, runs `build/Setup-Repository.ps1 -WhatIf`, applies only after the owner's OK and ends with
`build/Test-RepositorySetup.ps1`.

#### Scenario: Missing admin rights
- **WHEN** `gh api repos/trosinde/SonarQube-mcp --jq .permissions.admin` prints `false`
- **THEN** the command stops before the dry run and says that admin rights are needed
