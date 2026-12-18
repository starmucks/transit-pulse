# Builds deploy/demo/data for the three-city on-demand demo (ADR-0016):
#   - HSL tram route 1009 sliced for 2026-11-04 14Z–15Z (replay archive only)
#   - Full entur-sky-vm + mbta-vp hour parquet for the same window
#   - Full GTFS zips for Live catalogue/schedule (HSL + Entur + MBTA); HSL is not sliced
#
# Requires the author's local collector mirror (override with env):
#   $env:TRANSITPULSE_ARCHIVE = 'D:\TransitPulse\archive'
#   $env:TRANSITPULSE_GTFS    = 'D:\TransitPulse\gtfs'
#
# Run from anywhere; paths resolve relative to this script / the repo root.
$ErrorActionPreference = "Stop"

$demoRoot = $PSScriptRoot
$repoRoot = (Resolve-Path (Join-Path $demoRoot "..\..")).Path
$data = Join-Path $demoRoot "data"
$archiveDest = Join-Path $data "archive"
$sliceTmp = Join-Path $demoRoot ".slice-tmp"

$archiveRoot = if ($env:TRANSITPULSE_ARCHIVE) { $env:TRANSITPULSE_ARCHIVE } else { "D:\TransitPulse\archive" }
$gtfsRoot = if ($env:TRANSITPULSE_GTFS) { $env:TRANSITPULSE_GTFS } else { "D:\TransitPulse\gtfs" }

$from = "2026-11-04T14:00:00Z"
$to = "2026-11-04T15:00:00Z"
$day = "2026-11-04"
$hourStamp = "20261104T14Z"

$hslGtfsZip = Join-Path $gtfsRoot "hsl\2026-11-03T1433Z.zip"
$enturGtfsZip = Join-Path $gtfsRoot "entur-sky\2026-11-03T1433Z.zip"
$mbtaGtfsZip = Join-Path $gtfsRoot "mbta\2026-11-04T0232Z.zip"

$enturParquet = Join-Path $archiveRoot "entur-sky-vm\$day\entur-sky-vm-$hourStamp-0.parquet"
$mbtaParquet = Join-Path $archiveRoot "mbta-vp\$day\mbta-vp-$hourStamp-0.parquet"

function Assert-Path([string]$Path, [string]$Label) {
    if (-not (Test-Path -LiteralPath $Path)) {
        throw "Missing $Label at $Path. Set TRANSITPULSE_ARCHIVE / TRANSITPULSE_GTFS or install the local D:\TransitPulse mirror."
    }
}

Assert-Path $archiveRoot "archive root"
Assert-Path $gtfsRoot "GTFS root"
Assert-Path $hslGtfsZip "HSL GTFS zip"
Assert-Path $enturGtfsZip "Entur GTFS zip"
Assert-Path $mbtaGtfsZip "MBTA GTFS zip"
Assert-Path $enturParquet "Entur hour parquet"
Assert-Path $mbtaParquet "MBTA hour parquet"

Write-Host "Slicing HSL route 1009 for $from .. $to ..."
if (Test-Path $sliceTmp) { Remove-Item -Recurse -Force $sliceTmp }
dotnet run --project (Join-Path $repoRoot "tools\SliceReplayFixture\SliceReplayFixture.csproj") -c Release --no-launch-profile -- `
    --from $from --to $to `
    $archiveRoot $hslGtfsZip $sliceTmp 1009
if ($LASTEXITCODE -ne 0) {
    throw "SliceReplayFixture failed with exit code $LASTEXITCODE"
}

Write-Host "Staging demo data under $data ..."
if (Test-Path $data) { Remove-Item -Recurse -Force $data }
New-Item -ItemType Directory -Force -Path $archiveDest | Out-Null

Copy-Item -Path (Join-Path $sliceTmp "archive\*") -Destination $archiveDest -Recurse -Force

$enturArchiveDir = Join-Path $archiveDest "entur-sky-vm\$day"
$mbtaArchiveDir = Join-Path $archiveDest "mbta-vp\$day"
New-Item -ItemType Directory -Force -Path $enturArchiveDir | Out-Null
New-Item -ItemType Directory -Force -Path $mbtaArchiveDir | Out-Null
Copy-Item -LiteralPath $enturParquet -Destination $enturArchiveDir -Force
Copy-Item -LiteralPath $mbtaParquet -Destination $mbtaArchiveDir -Force

function Publish-GtfsZip([string]$FeedId, [string]$SourceZip, [string]$Stamp, [switch]$FromDirectory) {
    $destDir = Join-Path $data "gtfs\$FeedId"
    New-Item -ItemType Directory -Force -Path $destDir | Out-Null
    $zipPath = Join-Path $destDir "$Stamp.zip"
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    if ($FromDirectory) {
        Compress-Archive -Path (Join-Path $SourceZip "*") -DestinationPath $zipPath -Force
    }
    else {
        Copy-Item -LiteralPath $SourceZip -Destination $zipPath -Force
    }
    $hash = (Get-FileHash -Algorithm SHA256 -Path $zipPath).Hash.ToLowerInvariant()
    Set-Content -Path "$zipPath.sha256" -Value $hash -NoNewline
    Write-Host "  gtfs/$FeedId -> $zipPath ($hash)"
}

# Full HSL GTFS so Live catalogue/routes match MQTT; sliced GTFS stays unused (archive-only slice).
Publish-GtfsZip -FeedId "hsl" -SourceZip $hslGtfsZip -Stamp "2026-11-03T1433Z"
Publish-GtfsZip -FeedId "entur-sky" -SourceZip $enturGtfsZip -Stamp "2026-11-03T1433Z"
Publish-GtfsZip -FeedId "mbta" -SourceZip $mbtaGtfsZip -Stamp "2026-11-04T0232Z"

Remove-Item -Recurse -Force $sliceTmp

Write-Host "Golden three-city hour ready under $data"
Write-Host "  window  -> $from .. $to"
Write-Host "  archive -> $archiveDest (hsl sliced + entur-sky-vm + mbta-vp)"
Write-Host "  gtfs    -> full hsl + entur-sky + mbta (Live catalogue)"
