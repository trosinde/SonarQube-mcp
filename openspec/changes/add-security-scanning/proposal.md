# Proposal

## Why

The owner wants static security analysis (SAST) in the pipeline of every MCP server and dependency analysis (SCA) as
the final check before a release. He also wants to load the SBOM of every release into a self-hosted
Dependency-Track, so every release has to carry one. Today the pipelines build, test, check licences and sign, but
nothing looks for vulnerable code patterns or known vulnerabilities in NuGet dependencies.

## What Changes

- New workflow `.github/workflows/security.yml` with two jobs, on push to `main`, pull requests, weekly and on demand:
  - `CodeQL (C#)`: GitHub CodeQL code scanning, `build-mode: none`, query suite `security-and-quality`. Results appear
    under Security › Code scanning and as annotations on pull requests.
  - `SCA (dependencies)`: CycloneDX SBOM of the shipped projects (`build/sbom.slnf`), Grype scan of the SBOM, fails on
    vulnerabilities of severity high or critical, SBOM uploaded as artifact `sbom`.
- New file `build/sbom.slnf`: solution filter with the shipped executables; their project references are followed.
- `release.yml`: after `build/Build-Release.ps1` and before the GitHub release is created, the same SBOM is generated
  from the release build and scanned – the final check; a high or critical finding stops the release. The SBOM is
  attached as `SonarMcp-<version>-sbom.cdx.json`, listed in `SHA256SUMS.txt` and checked as a mandatory asset.

Out of scope: making the new checks required in the ruleset (repository setting; the owner may add `CodeQL (C#)` and
`SCA (dependencies)` later), uploading SBOMs to Dependency-Track, licence checks (stay in `build/check-licenses.py`),
scanning the .NET runtime bundled by the self-contained publish, secret scanning and Dependabot alerts (repository
settings), NuGet package changes.

## Capabilities

### New Capabilities

- `security-scanning`: static analysis, dependency scan with SBOM, SBOM and gate in the release.

### Modified Capabilities

None.

## Impact

- New: `.github/workflows/security.yml`, `build/sbom.slnf`.
- `.github/workflows/release.yml`: three new steps before "Create GitHub release", one more mandatory asset.
  `build/Build-Release.ps1` is unchanged.
- Third-party actions: `github/codeql-action` (GitHub), `anchore/scan-action` (Grype). .NET tool `CycloneDX` (Apache-2.0)
  is installed in the workflow only, not referenced by any project.
- No change to `ci.yml`, the ruleset or the product.
