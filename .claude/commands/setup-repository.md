---
description: Apply and audit the GitHub repository setup of trosinde/SonarQube-mcp (ruleset, settings, signing certificate) – owner only, needs gh with admin rights
---

Bring trosinde/SonarQube-mcp to the repository state of the capability `repository-setup` (OpenSpec change
`align-with-mcp-family`). This needs admin rights on the repository through the owner's own `gh` login, so it runs
only in a local Claude Code session of the owner, never in a cloud session.

Work step by step and stop at the first failure; report what failed and the exact output.

1. **Preconditions** – check, do not install anything without asking:
   - `pwsh --version` is 7 or later.
   - `gh auth status` shows the account `trosinde`, and
     `gh api repos/trosinde/SonarQube-mcp --jq .permissions.admin` prints `true`. If it prints `false`, stop and say
     that admin rights are needed.
   - The working tree is clean (`git status --porcelain` is empty) and `build/Setup-Repository.ps1` exists.
2. **Dry run**: `pwsh ./build/Setup-Repository.ps1 -WhatIf`. Show the owner the list of changes it would make and ask
   for a go before continuing. Expected after `align-with-mcp-family`: squash commit title and message
   (`PR_TITLE`/`PR_BODY`) and the ruleset (required checks bound to GitHub Actions, branch up to date before merging);
   the signing certificate is reused.
3. **Apply**: `pwsh ./build/Setup-Repository.ps1`. It is idempotent. It sets the repository settings, security
   features, Actions settings and the ruleset "main protection". With both secrets `SIGNING_PFX_BASE64` and
   `SIGNING_PFX_PASSWORD` set and a valid `build/signing/SonarMcp.cer` it prints
   `Signing certificate: reused <thumbprint>` and touches neither. Never print, log or commit a PFX or its password.
   Exit code 0 = everything matches; 1 = deviations (they are listed with `DIFF`): report them and stop.
4. **Audit again**: `pwsh ./build/Test-RepositorySetup.ps1` must report only `OK`.
5. **Only if a new certificate was created** (`-RenewCertificate` or expired): `main` is protected, so through a
   pull request:
   - Read the thumbprint and expiry with
     `pwsh -c "$c = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new('build/signing/SonarMcp.cer'); '{0} {1:yyyy-MM-dd}' -f $c.Thumbprint, $c.NotAfter"`.
   - Update thumbprint and date in `SECURITY.md`.
   - Branch `chore/signing-certificate`, commit `build/signing/SonarMcp.cer` and `SECURITY.md` only
     (check `git status` – no `.pfx` anywhere), push, open a pull request "Update public signing certificate" with
     `gh pr create`, wait for the checks (`gh pr checks --watch`) and tell the owner the PR is ready to merge.
6. **Report**: audit result, certificate (reused or new thumbprint and expiry), PR link if any. Tags are created only
   after the owner says so.
