# Prepares deploy/demo/data/gtfs for the live demo map.
# Downloads the current HSL, Entur and MBTA snapshots and fails if today is not covered.
# Kept as the historical script name; archive golden-hour replay is no longer prepared.
$ErrorActionPreference = "Stop"

$demoRoot = $PSScriptRoot
$repoRoot = (Resolve-Path (Join-Path $demoRoot "..\..")).Path
$gtfs = Join-Path $demoRoot "data\gtfs"
$archive = Join-Path $demoRoot "data\archive"
$checker = Join-Path $demoRoot "check-gtfs-coverage.py"

New-Item -ItemType Directory -Force -Path $gtfs | Out-Null
& (Join-Path $repoRoot "tools\fetch-gtfs-snapshots.ps1") -Root $gtfs
if ($LASTEXITCODE -ne 0) {
    throw "GTFS download failed with exit code $LASTEXITCODE"
}

python $checker $gtfs
if ($LASTEXITCODE -ne 0) {
    throw "GTFS coverage check failed with exit code $LASTEXITCODE"
}

if (Test-Path -LiteralPath $archive) {
    Remove-Item -Recurse -Force $archive
}

Write-Host "Live demo GTFS ready under $gtfs"
