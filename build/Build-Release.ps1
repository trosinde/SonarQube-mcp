<#
.SYNOPSIS
  Builds, tests, signs and packages SonarQube MCP Manager. Same script locally and in the release workflow.

.DESCRIPTION
  1. dotnet restore / build / test (Release; unit and end-to-end tests, skipped with -SkipTests)
  2. publishes sonar-mcp.exe self-contained (win-x64) into artifacts\pack
  3. signs sonar-mcp.exe in the pack folder with signtool (only with a certificate) and checks that the
     signer is the pinned release certificate (build\signing\SonarMcp.cer)
  4. zips the pack folder to <OutputDir>\SonarMcp-<Version>-win-x64.zip
  5. writes SHA256SUMS.txt

  Signing: with -PfxPath the certificate is imported into Cert:\CurrentUser\My for the duration of the build
  and signtool signs by thumbprint (/sha1). The password is a SecureString and never appears on a command
  line or in a log. The certificate is removed again at the end, also on failure.
  -CertificateThumbprint uses a certificate that is already installed (local builds). Without either,
  nothing is signed and the script warns that the release is NOT signed.

.PARAMETER Version
  Release version, e.g. 0.1.0 or 0.1.0-rc.1.
.PARAMETER PfxPath
  Code signing certificate as PFX file. Requires -PfxPassword. Not together with -CertificateThumbprint.
.PARAMETER PfxPassword
  Password of the PFX file as SecureString.
.PARAMETER CertificateThumbprint
  Thumbprint of a code signing certificate already installed in Cert:\CurrentUser\My.
.PARAMETER TimestampUrl
  RFC 3161 timestamp server.
.PARAMETER OutputDir
  Output folder for all release files, relative to the repository root or absolute.
.PARAMETER SkipTests
  Skips the tests (local packaging tests only).

.EXAMPLE
  ./build/Build-Release.ps1 -Version 0.1.0-rc.1
.EXAMPLE
  ./build/Build-Release.ps1 -Version 0.1.0 -PfxPath $env:RUNNER_TEMP\signing.pfx -PfxPassword $securePassword
#>
[CmdletBinding(DefaultParameterSetName = 'Unsigned')]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')]
    [string] $Version,

    [Parameter(Mandatory, ParameterSetName = 'Pfx')]
    [string] $PfxPath,

    [Parameter(Mandatory, ParameterSetName = 'Pfx')]
    [securestring] $PfxPassword,

    [Parameter(Mandatory, ParameterSetName = 'Thumbprint')]
    [ValidatePattern('^[0-9A-Fa-f]{40}$')]
    [string] $CertificateThumbprint,

    [string] $TimestampUrl = 'http://timestamp.digicert.com',

    [string] $OutputDir = 'artifacts/release',

    [switch] $SkipTests
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$PSNativeCommandUseErrorActionPreference = $true

if (-not $IsWindows -and $PSVersionTable.PSEdition -eq 'Core') {
    throw 'Build-Release.ps1 needs Windows (win-x64 publish, signtool).'
}

$Runtime = 'win-x64'
$Exe = 'sonar-mcp.exe'

$root = Split-Path $PSScriptRoot -Parent
$OutputDir = if ([IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $root $OutputDir }
$artifacts = Join-Path $root 'artifacts'
$pack = Join-Path $artifacts 'pack'
$zip = Join-Path $OutputDir "SonarMcp-$Version-$Runtime.zip"

function Invoke-Step([string] $Title, [scriptblock] $Action) {
    Write-Host ''
    Write-Host "==> $Title" -ForegroundColor Cyan
    $global:LASTEXITCODE = 0
    & $Action
    if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) { throw "$Title failed (exit $LASTEXITCODE)." }
}

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
Write-Host "Version: $Version"

$importedThumbprint = $null
Push-Location $root
try {
    Remove-Item $pack, $OutputDir -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force $pack, $OutputDir | Out-Null
    $common = @('-c', 'Release', "-p:Version=$Version", '--nologo')

    Invoke-Step 'Restore' { dotnet restore SonarMcp.sln --nologo }
    Invoke-Step 'Build' { dotnet build SonarMcp.sln @common --no-restore }
    if ($SkipTests) {
        Write-Warning 'Tests skipped (-SkipTests).'
    } else {
        Invoke-Step 'Unit and contract tests' { dotnet run --project tests/SonarMcp.Tests -c Release --no-build }
        Invoke-Step 'End-to-end tests (simulator)' { dotnet run --project tests/SonarMcp.IntegrationTests -c Release --no-build }
    }

    # Self-contained, so no .NET runtime is needed on the target machine.
    $publish = $common + @('-r', $Runtime, '--self-contained', 'true', '-p:DebugType=none', '-o', $pack)
    Invoke-Step "Publish $Exe" { dotnet publish src/SonarMcp.Server/SonarMcp.Server.csproj @publish }
    $exePath = Join-Path $pack $Exe
    if (-not (Test-Path $exePath)) { throw "$Exe missing in the pack folder." }
    Get-ChildItem $pack -Recurse -Filter '*.pdb' | Remove-Item

    if ($PfxPath) {
        $cert = Import-PfxCertificate -FilePath $PfxPath -CertStoreLocation Cert:\CurrentUser\My -Password $PfxPassword
        $importedThumbprint = $cert.Thumbprint
        $CertificateThumbprint = $cert.Thumbprint
        Write-Host "Signing certificate: $($cert.Subject), valid until $($cert.NotAfter.ToString('yyyy-MM-dd'))"
    }
    if ($CertificateThumbprint) {
        $CertificateThumbprint = $CertificateThumbprint.ToUpperInvariant()
        $pinned = [Security.Cryptography.X509Certificates.X509Certificate2]::new(
            (Join-Path $PSScriptRoot 'signing/SonarMcp.cer')).Thumbprint
        if ($CertificateThumbprint -ne $pinned) {
            throw "Signing certificate $CertificateThumbprint is not the release certificate $pinned (build/signing/SonarMcp.cer)."
        }
        $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending | Select-Object -First 1
        if (-not $signtool) { throw 'signtool.exe not found (Windows SDK).' }
        Invoke-Step "Sign $Exe" {
            & $signtool.FullName sign /sha1 $CertificateThumbprint /s My /fd sha256 /tr $TimestampUrl /td sha256 $exePath
        }
        $signature = Get-AuthenticodeSignature $exePath
        if ($signature.SignerCertificate.Thumbprint -ne $pinned) { throw "$Exe is not signed with the release certificate." }
        if (-not $signature.TimeStamperCertificate) { throw "$Exe signature has no timestamp." }
        Write-Host "Signed: $Exe ($($signature.Status))"
    } else {
        Write-Warning "No certificate: $Exe is NOT signed."
    }

    Invoke-Step 'Zip' { Compress-Archive -Path (Join-Path $pack '*') -DestinationPath $zip -Force }

    $sums = Get-ChildItem $OutputDir -File | Where-Object Name -ne 'SHA256SUMS.txt' | Sort-Object Name |
        ForEach-Object { '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name }
    [IO.File]::WriteAllLines((Join-Path $OutputDir 'SHA256SUMS.txt'), [string[]] $sums)

    Write-Host ''
    Write-Host "Release files in ${OutputDir}:" -ForegroundColor Green
    Get-ChildItem $OutputDir -File | ForEach-Object { Write-Host "  $($_.Name)" }
} finally {
    if ($importedThumbprint) {
        Remove-Item "Cert:\CurrentUser\My\$importedThumbprint" -ErrorAction SilentlyContinue
    }
    Pop-Location
}
