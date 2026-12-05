# Publishes the self-contained single-file Windows app into artifacts\publish\win-x64
# and checks the output against installer\size-budget.txt.
#
# Usage: powershell -ExecutionPolicy Bypass -File scripts\publish-win.ps1
# Runs on Windows with the .NET 10 SDK installed.
$ErrorActionPreference = 'Stop'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

Set-Location -Path (Join-Path $PSScriptRoot '..')

$project = 'src\Kariera.Shell'
$out = 'artifacts\publish\win-x64'
$budgetFile = 'installer\size-budget.txt'
$mib = 1MB

if (-not (Test-Path $budgetFile)) { throw "size budget file not found: $budgetFile" }
# First non-comment, non-empty line holds the budget in MiB.
$budgetLine = Get-Content $budgetFile |
    Where-Object { $_.Trim() -ne '' -and -not $_.TrimStart().StartsWith('#') } |
    Select-Object -First 1
$budgetMib = 0
if (-not [int]::TryParse($budgetLine.Trim(), [ref]$budgetMib)) {
    throw "size budget must be a whole number of MiB, got '$budgetLine'"
}

if (Test-Path $out) { Remove-Item -Recurse -Force $out }
& dotnet publish $project -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $out
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

$exe = Join-Path $out 'Kariera.exe'
if (-not (Test-Path $exe)) { throw "expected $exe after publish" }

# Size of the whole publish folder: this is what the installer packs.
$totalBytes = (Get-ChildItem -Recurse -File $out | Measure-Object -Property Length -Sum).Sum
$exeBytes = (Get-Item $exe).Length
$totalMib = [math]::Round($totalBytes / $mib, 1)

Write-Host ("Kariera.exe:   {0:N0} bytes ({1} MiB)" -f $exeBytes, [math]::Round($exeBytes / $mib, 1))
Write-Host ("publish total: {0:N0} bytes ({1} MiB)" -f $totalBytes, $totalMib)
Write-Host "size budget:   $budgetMib MiB ($budgetFile)"

if ($totalBytes -gt ($budgetMib * $mib)) {
    throw "FAIL: publish output ($totalMib MiB) exceeds the size budget ($budgetMib MiB)."
}
Write-Host 'OK: within the size budget.'
