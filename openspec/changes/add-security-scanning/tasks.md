# Tasks

## 1. Static analysis

- [x] 1.1 `.github/workflows/security.yml`: job `CodeQL (C#)` (`github/codeql-action` v4, `build-mode: none`,
      `security-and-quality`), triggers push to `main`, pull request, weekly, dispatch
- [x] 1.2 Verify on this pull request: the job is green and the analysis is uploaded to code scanning

## 2. Dependency scan

- [x] 2.1 `build/sbom.slnf` with the shipped executables
- [x] 2.2 Job `SCA (dependencies)`: restore, CycloneDX SBOM, artifact `sbom`, Grype with `severity-cutoff: high`
- [x] 2.3 Verify on this pull request: SBOM lists the NuGet packages of the shipped projects and no test packages;
      job result reported in the pull request

## 3. Release gate

- [x] 3.1 `release.yml`: steps "SBOM (CycloneDX)", "Scan SBOM", "Add SBOM to the release assets" before "Create
      GitHub release"; SBOM in `SHA256SUMS.txt`
- [x] 3.2 Asset check: `SonarMcp-<v>-sbom.cdx.json` mandatory
- [x] 3.3 Verify the same steps on a Windows runner in this pull request (temporary job, removed before review)
- [ ] 3.4 Verify with the next release tag: asset present, hash in `SHA256SUMS.txt`, import into Dependency-Track works
