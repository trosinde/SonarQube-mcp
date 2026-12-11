## ADDED Requirements

### Requirement: Static analysis
The repository SHALL run GitHub CodeQL code scanning for C# with the query suite `security-and-quality` in the job
`CodeQL (C#)` of `.github/workflows/security.yml` on every push to `main`, every pull request, weekly and on demand. The
analysis SHALL NOT need a Windows build (`build-mode: none`). Results SHALL be uploaded to the repository's code
scanning.

#### Scenario: Pull request
- **WHEN** a pull request is opened or updated
- **THEN** the job `CodeQL (C#)` analyses the C# sources and its alerts appear under Security › Code scanning

#### Scenario: No code change
- **WHEN** the weekly schedule runs on `main`
- **THEN** CodeQL analyses `main` again with the current queries

### Requirement: Dependency scan
The job `SCA (dependencies)` of `.github/workflows/security.yml` SHALL, on the same triggers as the static analysis,
create a CycloneDX JSON SBOM of the shipped projects listed in `build/sbom.slnf` and their project references, upload
it as artifact `sbom`, and scan it with Grype. The job SHALL fail when a dependency has a known vulnerability of
severity high or critical and SHALL list the findings in the job log. Test projects SHALL NOT be part of the SBOM.

#### Scenario: Vulnerable dependency
- **WHEN** a pull request adds a NuGet package version with a known critical vulnerability to a shipped project
- **THEN** `SCA (dependencies)` fails and its log names the package, the version and the vulnerability

#### Scenario: Medium finding only
- **WHEN** the only known vulnerability of the dependencies has severity medium
- **THEN** `SCA (dependencies)` passes

#### Scenario: SBOM artifact
- **WHEN** `SCA (dependencies)` runs
- **THEN** the run has an artifact `sbom` with `sbom.cdx.json`, also when the scan fails

### Requirement: Release SBOM and gate
The release workflow SHALL, after building and packaging and before publishing anything, create the CycloneDX JSON
SBOM of the shipped projects from the release build and scan it with Grype; a vulnerability of severity high or
critical SHALL stop the release. The SBOM SHALL be attached to the GitHub release as
`SonarMcp-<version>-sbom.cdx.json`, carry the release version, be listed in `SHA256SUMS.txt`, and be a mandatory
asset of the release.

#### Scenario: Clean release
- **WHEN** the tag `v1.2.3` is pushed and no dependency has a high or critical vulnerability
- **THEN** the GitHub release `v1.2.3` has the asset `SonarMcp-1.2.3-sbom.cdx.json` and `SHA256SUMS.txt` lists its hash

#### Scenario: Critical finding at release time
- **WHEN** the tag is pushed and a shipped dependency has a known critical vulnerability
- **THEN** the release job fails before the GitHub release is created and the log names the finding

#### Scenario: SBOM missing
- **WHEN** the SBOM was not written to `artifacts/release`
- **THEN** the asset check fails and no release is created
