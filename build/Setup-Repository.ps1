#Requires -Version 7.0
<#
.SYNOPSIS
  Change 0 "setup-repository": configures trosinde/SonarQube-mcp like trosinde/AzDO-mcp.

.DESCRIPTION
  Runs once and can be repeated. Uses gh with your login. Sets repository options, security
  features and the ruleset "main protection", creates a new self-signed code signing certificate
  (CN=SonarQube MCP Manager) unless one exists, stores it as Actions secrets and writes the public
  part to build/signing/SonarMcp.cer. At the end every setting is read back and differences are reported.

  Secrets never appear on the command line, in the log or in the repository.

.PARAMETER Repo
  owner/name, default trosinde/SonarQube-mcp.

.PARAMETER SkipCertificate
  Do not create or upload the signing certificate.

.PARAMETER VerifyOnly
  Only read back and compare.
#>
[CmdletBinding()]
param(
    [string] $Repo = 'trosinde/SonarQube-mcp',
    [switch] $SkipCertificate,
    [switch] $VerifyOnly
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Invoke-Gh {
    param([string] $Method, [string] $Path, [object] $Body)
    $ghArgs = @('api', '-X', $Method, $Path, '-H', 'Accept: application/vnd.github+json')
    if ($null -ne $Body) {
        $json = $Body | ConvertTo-Json -Depth 20 -Compress
        $out = $json | gh @ghArgs --input - 2>&1
    } else {
        $out = gh @ghArgs 2>&1
    }
    if ($LASTEXITCODE -ne 0) { throw "gh api $Method $Path failed: $out" }
    if ($out) { return ($out | Out-String | ConvertFrom-Json -Depth 20) }
}

$ruleset = @{
    name        = 'main protection'
    target      = 'branch'
    enforcement = 'active'
    conditions  = @{ ref_name = @{ include = @('~DEFAULT_BRANCH', 'refs/heads/main'); exclude = @() } }
    bypass_actors = @(@{ actor_id = 5; actor_type = 'RepositoryRole'; bypass_mode = 'pull_request' })
    rules = @(
        @{ type = 'deletion' },
        @{ type = 'non_fast_forward' },
        @{ type = 'pull_request'; parameters = @{
            # Single maintainer: no second reviewer. The owner reviews the PR and merges it;
            # the required checks below still have to pass.
            required_approving_review_count   = 0
            dismiss_stale_reviews_on_push     = $false
            require_last_push_approval        = $false
            required_review_thread_resolution = $true
            require_code_owner_review         = $false
            allowed_merge_methods             = @('squash')
        } },
        @{ type = 'required_status_checks'; parameters = @{
            strict_required_status_checks_policy = $false
            required_status_checks = @(
                @{ context = 'Build and test (Windows)' },
                @{ context = 'OpenSpec validate' }
            )
        } }
    )
}

if (-not $VerifyOnly) {
    Write-Host "Repository options for $Repo"
    Invoke-Gh PATCH "repos/$Repo" @{
        visibility             = 'public'
        has_issues             = $true
        has_wiki               = $false
        has_projects           = $false
        has_discussions        = $false
        allow_squash_merge     = $true
        allow_merge_commit     = $false
        allow_rebase_merge     = $false
        allow_auto_merge       = $false
        delete_branch_on_merge = $true
        security_and_analysis  = @{
            secret_scanning                 = @{ status = 'enabled' }
            secret_scanning_push_protection = @{ status = 'enabled' }
        }
    } | Out-Null

    Write-Host 'Security features'
    Invoke-Gh PUT "repos/$Repo/vulnerability-alerts" $null | Out-Null
    Invoke-Gh PUT "repos/$Repo/automated-security-fixes" $null | Out-Null
    Invoke-Gh PUT "repos/$Repo/private-vulnerability-reporting" $null | Out-Null

    Write-Host "Ruleset '$($ruleset.name)'"
    $existing = @(Invoke-Gh GET "repos/$Repo/rulesets" $null) | Where-Object { $_.name -eq $ruleset.name }
    if ($existing) {
        Invoke-Gh PUT "repos/$Repo/rulesets/$($existing[0].id)" $ruleset | Out-Null
    } else {
        Invoke-Gh POST "repos/$Repo/rulesets" $ruleset | Out-Null
    }

    if (-not $SkipCertificate) {
        $subject = 'CN=SonarQube MCP Manager'
        $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $subject -and $_.NotAfter -gt (Get-Date).AddDays(30) } | Select-Object -First 1
        if (-not $cert) {
            Write-Host "Creating certificate $subject (RSA 3072, 3 years)"
            $cert = New-SelfSignedCertificate -Subject $subject -Type CodeSigningCert -CertStoreLocation Cert:\CurrentUser\My `
                -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -KeyExportPolicy Exportable -NotAfter (Get-Date).AddYears(3)
        } else {
            Write-Host "Using existing certificate $($cert.Thumbprint)"
        }

        $pfx = Join-Path ([IO.Path]::GetTempPath()) ("sonarmcp-" + [guid]::NewGuid().ToString('N') + '.pfx')
        try {
            $bytes = [byte[]]::new(32)
            [Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
            $plain = [Convert]::ToBase64String($bytes)
            $secure = ConvertTo-SecureString $plain -AsPlainText -Force
            Export-PfxCertificate -Cert $cert -FilePath $pfx -Password $secure | Out-Null
            # Secrets via stdin: never on the command line or in the log.
            [Convert]::ToBase64String([IO.File]::ReadAllBytes($pfx)) | gh secret set SIGNING_PFX_BASE64 --repo $Repo
            if ($LASTEXITCODE -ne 0) { throw 'gh secret set SIGNING_PFX_BASE64 failed' }
            $plain | gh secret set SIGNING_PFX_PASSWORD --repo $Repo
            if ($LASTEXITCODE -ne 0) { throw 'gh secret set SIGNING_PFX_PASSWORD failed' }
        } finally {
            if (Test-Path $pfx) { Remove-Item $pfx -Force }
            $plain = $null
        }

        $cer = Join-Path $PSScriptRoot 'signing/SonarMcp.cer'
        New-Item -ItemType Directory -Force (Split-Path $cer) | Out-Null
        Export-Certificate -Cert $cert -FilePath $cer -Type CERT | Out-Null
        Write-Host "Public certificate written to $cer – commit it and put this thumbprint into SECURITY.md and the manual:"
        Write-Host "  $($cert.Thumbprint)"
    }
}

# ---- read back and compare ------------------------------------------------------------------
$diffs = [Collections.Generic.List[string]]::new()
function Expect([string] $what, $actual, $expected) {
    if ("$actual" -ne "$expected") { $diffs.Add("$what is '$actual', expected '$expected'") }
}

$r = Invoke-Gh GET "repos/$Repo" $null
Expect 'visibility' $r.visibility 'public'
Expect 'has_issues' $r.has_issues $true
Expect 'has_wiki' $r.has_wiki $false
Expect 'has_projects' $r.has_projects $false
Expect 'has_discussions' $r.has_discussions $false
Expect 'allow_squash_merge' $r.allow_squash_merge $true
Expect 'allow_merge_commit' $r.allow_merge_commit $false
Expect 'allow_rebase_merge' $r.allow_rebase_merge $false
Expect 'allow_auto_merge' $r.allow_auto_merge $false
Expect 'delete_branch_on_merge' $r.delete_branch_on_merge $true
Expect 'secret_scanning' $r.security_and_analysis.secret_scanning.status 'enabled'
Expect 'secret_scanning_push_protection' $r.security_and_analysis.secret_scanning_push_protection.status 'enabled'

$fixes = Invoke-Gh GET "repos/$Repo/automated-security-fixes" $null
Expect 'automated security fixes' $fixes.enabled $true
$pvr = Invoke-Gh GET "repos/$Repo/private-vulnerability-reporting" $null
Expect 'private vulnerability reporting' $pvr.enabled $true

$rs = @(Invoke-Gh GET "repos/$Repo/rulesets" $null) | Where-Object { $_.name -eq 'main protection' }
if (-not $rs) {
    $diffs.Add("ruleset 'main protection' missing")
} else {
    $full = Invoke-Gh GET "repos/$Repo/rulesets/$($rs[0].id)" $null
    Expect 'ruleset enforcement' $full.enforcement 'active'
    $types = ($full.rules | ForEach-Object type | Sort-Object) -join ','
    Expect 'ruleset rules' $types 'deletion,non_fast_forward,pull_request,required_status_checks'
    $checks = (($full.rules | Where-Object type -eq 'required_status_checks').parameters.required_status_checks | ForEach-Object context | Sort-Object) -join ','
    Expect 'required checks' $checks 'Build and test (Windows),OpenSpec validate'
}

if (-not $SkipCertificate) {
    $secrets = (gh secret list --repo $Repo --json name | ConvertFrom-Json).name
    foreach ($s in 'SIGNING_PFX_BASE64', 'SIGNING_PFX_PASSWORD') {
        if ($secrets -notcontains $s) { $diffs.Add("secret $s missing") }
    }
}

if ($diffs.Count -gt 0) {
    Write-Warning "Differences:`n  $($diffs -join "`n  ")"
    exit 1
}
Write-Host 'All settings as expected.'
