# Code-signing TEMPLATE for Kariera.exe and Kariera-Setup-<version>.exe using signtool.
#
# No secrets live in this repository. The certificate comes from the environment, one of:
#   A) Certificate in a store or on a hardware token (typical for EV/OV tokens and cloud HSMs):
#        KARIERA_SIGN_THUMBPRINT   thumbprint of the certificate in CurrentUser\My
#   B) PFX file supplied as a base64 secret (for example a CI secret store):
#        KARIERA_SIGN_PFX_BASE64   base64 of the .pfx bytes
#        KARIERA_SIGN_PFX_PASSWORD password of the .pfx (secret)
# Always required:
#   KARIERA_SIGN_TIMESTAMP_URL  RFC 3161 timestamp server chosen by you (no default is assumed here)
# Optional:
#   SIGNTOOL                    full path to signtool.exe if it is not on PATH
#
# Usage: powershell -ExecutionPolicy Bypass -File scripts\sign-win.ps1 -Path artifacts\installer\Kariera-Setup-0.1.0.exe
param(
    [Parameter(Mandatory = $true)]
    [string[]]$Path,
    [string]$Description = 'Kariera'
)

$ErrorActionPreference = 'Stop'

function Find-Signtool {
    if ($env:SIGNTOOL -and (Test-Path $env:SIGNTOOL)) { return $env:SIGNTOOL }
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $kits = Get-ChildItem -Path "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Filter signtool.exe -Recurse -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -like '*x64*' } | Sort-Object FullName -Descending | Select-Object -First 1
    if ($kits) { return $kits.FullName }
    throw 'signtool.exe not found. Install the Windows SDK or set $env:SIGNTOOL.'
}

$timestamp = $env:KARIERA_SIGN_TIMESTAMP_URL
if (-not $timestamp) { throw 'KARIERA_SIGN_TIMESTAMP_URL is not set.' }

$signtool = Find-Signtool
$tempPfx = $null
try {
    $signArgs = @('sign', '/fd', 'SHA256', '/td', 'SHA256', '/tr', $timestamp, '/d', $Description)

    if ($env:KARIERA_SIGN_THUMBPRINT) {
        $signArgs += @('/sha1', $env:KARIERA_SIGN_THUMBPRINT)
    }
    elseif ($env:KARIERA_SIGN_PFX_BASE64) {
        # Written to a private temp file, deleted in finally. Never echo the password.
        $tempPfx = Join-Path ([System.IO.Path]::GetTempPath()) ("kariera-sign-" + [guid]::NewGuid().ToString('N') + '.pfx')
        [System.IO.File]::WriteAllBytes($tempPfx, [System.Convert]::FromBase64String($env:KARIERA_SIGN_PFX_BASE64))
        $signArgs += @('/f', $tempPfx)
        if ($env:KARIERA_SIGN_PFX_PASSWORD) { $signArgs += @('/p', $env:KARIERA_SIGN_PFX_PASSWORD) }
    }
    else {
        throw 'No certificate configured: set KARIERA_SIGN_THUMBPRINT or KARIERA_SIGN_PFX_BASE64.'
    }

    foreach ($file in $Path) {
        if (-not (Test-Path $file)) { throw "file not found: $file" }
        Write-Host "Signing $file"
        & $signtool @signArgs $file
        if ($LASTEXITCODE -ne 0) { throw "signtool sign failed for $file (exit $LASTEXITCODE)" }

        & $signtool verify /pa /all $file
        if ($LASTEXITCODE -ne 0) { throw "signature verification failed for $file (exit $LASTEXITCODE)" }
    }
    Write-Host 'Signed and verified.'
}
finally {
    if ($tempPfx -and (Test-Path $tempPfx)) { Remove-Item -Force $tempPfx }
}
