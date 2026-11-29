# Downloads GTFS static snapshots into the collector layout used by Worker GtfsImport:
#   {root}/{feed}/{yyyy-MM-dd}THHmmZ.zip + .zip.sha256
# Same feeds/URLs as deploy/collector/gtfs-snapshot.sh. Zips stay under /data (gitignored).
# Uses curl.exe (Invoke-WebRequest can hang on large GCS downloads on Windows).
#
# Usage:
#   .\tools\fetch-gtfs-snapshots.ps1
#   .\tools\fetch-gtfs-snapshots.ps1 -Root data\gtfs -Feeds mbta,entur-sky
param(
    [string]$Root = (Join-Path (Split-Path $PSScriptRoot -Parent) "data\gtfs"),
    [string[]]$Feeds = @("hsl", "mbta", "entur-sky")
)

$ErrorActionPreference = "Stop"

$urls = @{
    "hsl"       = "https://infopalvelut.storage.hsldev.com/gtfs/hsl.zip"
    "mbta"      = "https://cdn.mbta.com/MBTA_GTFS.zip"
    "entur-sky" = "https://storage.googleapis.com/marduk-production/outbound/gtfs/rb_sky-aggregated-gtfs.zip"
}

$stamp = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd'T'HHmm'Z'")
$failed = $false
# Allow -Feeds mbta,entur-sky (one string) as well as -Feeds mbta,entur-sky (array).
$Feeds = $Feeds | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ }

foreach ($feed in $Feeds) {
    if (-not $urls.ContainsKey($feed)) {
        Write-Error "Unknown feed '$feed'. Known: $($urls.Keys -join ', ')"
    }

    $dir = Join-Path $Root $feed
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $tmp = Join-Path $dir ".download"
    $zip = Join-Path $dir "$stamp.zip"
    $sha = "$zip.sha256"
    $url = $urls[$feed]

    Write-Host "${feed}: downloading $url"
    Remove-Item -Force -ErrorAction SilentlyContinue $tmp
    & curl.exe -sS -L --fail --retry 5 --retry-delay 5 --connect-timeout 30 --max-time 1800 -o $tmp $url
    if ($LASTEXITCODE -ne 0) {
        Write-Host "${feed}: download failed (curl exit $LASTEXITCODE)" -ForegroundColor Red
        $failed = $true
        Remove-Item -Force -ErrorAction SilentlyContinue $tmp
        continue
    }

    try {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $archive = [System.IO.Compression.ZipFile]::OpenRead($tmp)
        $archive.Dispose()
    }
    catch {
        Write-Host "${feed}: downloaded file is not a valid zip" -ForegroundColor Red
        $failed = $true
        Remove-Item -Force -ErrorAction SilentlyContinue $tmp
        continue
    }

    Move-Item -Force $tmp $zip
    $hash = (Get-FileHash -Algorithm SHA256 -Path $zip).Hash.ToLowerInvariant()
    Set-Content -Path $sha -Value "$hash  $stamp.zip" -NoNewline
    $bytes = (Get-Item $zip).Length
    Write-Host "${feed}: saved $stamp.zip ($bytes bytes)"
}

if ($failed) {
    exit 1
}
