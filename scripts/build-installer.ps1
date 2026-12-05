# Builds installer\..\artifacts\installer\Kariera-Setup-<version>.exe with Inno Setup (ISCC).
#
# Prerequisites:
#   - Inno Setup 6 (https://jrsoftware.org/isinfo.php); set $env:ISCC to ISCC.exe if it is not in a default location.
#   - installer\redist\MicrosoftEdgeWebview2Setup.exe: the WebView2 Evergreen bootstrapper, downloaded by you
#     from Microsoft (see docs\INSTALLER.md). It is not committed to the repository.
#   - The publish output in artifacts\publish\win-x64 (run scripts\publish-win.ps1 first, or pass -Publish).
#
# Usage: powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1 -Version 0.1.0 [-Publish]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+(\.\d+)?$')]
    [string]$Version,
    [switch]$Publish
)

$ErrorActionPreference = 'Stop'
Set-Location -Path (Join-Path $PSScriptRoot '..')

function Find-Iscc {
    if ($env:ISCC -and (Test-Path $env:ISCC)) { return $env:ISCC }
    $candidates = @(
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
    )
    foreach ($c in $candidates) { if ($c -and (Test-Path $c)) { return $c } }
    throw 'ISCC.exe not found. Install Inno Setup 6 or set $env:ISCC to its path.'
}

if ($Publish) {
    & (Join-Path $PSScriptRoot 'publish-win.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'publish failed' }
}

$publishDir = 'artifacts\publish\win-x64'
$bootstrapper = 'installer\redist\MicrosoftEdgeWebview2Setup.exe'

if (-not (Test-Path (Join-Path $publishDir 'Kariera.exe'))) {
    throw "Missing $publishDir\Kariera.exe. Run scripts\publish-win.ps1 first (or pass -Publish)."
}
if (-not (Test-Path $bootstrapper)) {
    throw "Missing $bootstrapper. Download the WebView2 Evergreen bootstrapper from Microsoft and place it there (see docs\INSTALLER.md)."
}

$iscc = Find-Iscc
Write-Host "Using $iscc"
& $iscc `
    "/DMyAppVersion=$Version" `
    "/DPublishDir=..\$publishDir" `
    "/DWebView2Bootstrapper=..\$bootstrapper" `
    'installer\kariera.iss'
if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE" }

$setup = "artifacts\installer\Kariera-Setup-$Version.exe"
if (-not (Test-Path $setup)) { throw "expected $setup" }
$size = (Get-Item $setup).Length
Write-Host ("Built {0} ({1:N0} bytes, {2} MiB)" -f $setup, $size, [math]::Round($size / 1MB, 1))
Write-Host 'Next: scripts\sign-win.ps1 for the installer (optional but recommended), then scripts\make-update-manifest.sh.'
