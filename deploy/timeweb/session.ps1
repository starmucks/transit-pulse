# On-demand Timeweb session for the public demo (ADR-0022).
# Start creates a VM from the saved image. Stop deletes the VM.
# Powering the VM off in the panel still bills. Commands that spend money need -Apply.
#
#   .\session.ps1 presets
#   .\session.ps1 os
#   .\session.ps1 account
#   .\session.ps1 bake -Apply
#   .\session.ps1 capture -Apply
#   .\session.ps1 start -Apply
#   .\session.ps1 stop -Apply
#   .\session.ps1 status

param(
    [Parameter(Mandatory = $true, Position = 0)]
    [ValidateSet("presets", "os", "account", "bake", "capture", "start", "stop", "status")]
    [string]$Command,

    [switch]$Apply
)

$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$repoRoot = (Resolve-Path (Join-Path $here "..\..")).Path
$envFile = Join-Path $here ".env"
$stateFile = Join-Path $here ".state.json"
$caddyBackupDir = Join-Path $here "caddy-backup"
$api = "https://api.timeweb.cloud"

function Read-DotEnv([string]$Path) {
    $map = @{}
    if (-not (Test-Path -LiteralPath $Path)) {
        throw "Missing $Path. Copy deploy/timeweb/.env.example to deploy/timeweb/.env."
    }
    foreach ($line in Get-Content -LiteralPath $Path) {
        $trim = $line.Trim()
        if ($trim -eq "" -or $trim.StartsWith("#")) { continue }
        $eq = $trim.IndexOf("=")
        if ($eq -lt 1) { continue }
        $map[$trim.Substring(0, $eq).Trim()] = $trim.Substring($eq + 1).Trim()
    }
    return $map
}

function Require-Setting($Map, [string]$Name) {
    $value = [string]$Map[$Name]
    if ([string]::IsNullOrWhiteSpace($value)) {
        throw "Set $Name in deploy/timeweb/.env."
    }
    return $value
}

function Invoke-Timeweb {
    param(
        [string]$Method,
        [string]$Path,
        [object]$Body
    )
    $headers = @{ Authorization = "Bearer $($script:Token)" }
    $uri = "$api$Path"
    if ($null -eq $Body) {
        return Invoke-RestMethod -Method $Method -Uri $uri -Headers $headers
    }
    $json = $Body | ConvertTo-Json -Depth 6 -Compress
    return Invoke-RestMethod -Method $Method -Uri $uri -Headers $headers -ContentType "application/json" -Body $json
}

function Read-State {
    if (-not (Test-Path -LiteralPath $stateFile)) { return $null }
    return Get-Content -LiteralPath $stateFile -Raw | ConvertFrom-Json
}

function Write-State($State) {
    $State | ConvertTo-Json | Set-Content -LiteralPath $stateFile -Encoding utf8
}

function Get-Server([int]$Id) {
    return (Invoke-Timeweb GET "/api/v1/servers/$Id").server
}

function Get-ServerIpv4($Server) {
    foreach ($network in @($Server.networks)) {
        foreach ($ip in @($network.ips)) {
            if ($ip.type -eq "ipv4" -and $ip.ip) { return [string]$ip.ip }
        }
    }
    if ($Server.networks) {
        foreach ($network in @($Server.networks)) {
            foreach ($ip in @($network.ips)) {
                if ($ip.ip -and $ip.ip -notmatch ":") { return [string]$ip.ip }
            }
        }
    }
    return $null
}

function Wait-ServerOn([int]$Id) {
    for ($i = 0; $i -lt 60; $i++) {
        $server = Get-Server $Id
        $ip = Get-ServerIpv4 $server
        Write-Host ("server {0} status={1} ip={2}" -f $Id, $server.status, $ip)
        if ($server.status -eq "on" -and $ip) { return $server }
        if ($server.status -eq "no_paid") {
            throw "Server $Id is no_paid. Timeweb allows three VM creates per day; the fourth needs a month of the tariff on the balance, even if earlier VMs were deleted. The limit resets after 24 hours."
        }
        if ($server.status -in @("blocked", "permanent_blocked")) {
            throw "Server $Id is $($server.status)."
        }
        Start-Sleep -Seconds 10
    }
    throw "Server $Id did not become ready."
}

function Get-SshArgs([string]$Ip) {
    $args = @("-o", "StrictHostKeyChecking=accept-new", "-o", "ConnectTimeout=8")
    $identity = [string]$script:Cfg["SSH_IDENTITY"]
    if ($identity) { $args += @("-i", $identity) }
    return $args
}

function Reset-KnownHost([string]$Ip) {
    # A new VM from the saved image gets new SSH host keys on the same floating IP.
    & ssh-keygen -R $Ip | Out-Null
}

function Wait-Ssh([string]$Ip) {
    $user = if ($script:Cfg["SSH_USER"]) { $script:Cfg["SSH_USER"] } else { "root" }
    $sshArgs = Get-SshArgs $Ip
    Reset-KnownHost $Ip
    for ($i = 0; $i -lt 36; $i++) {
        & ssh @sshArgs "$user@$Ip" "echo ssh-ok" | Out-Null
        if ($LASTEXITCODE -eq 0) { return }
        Start-Sleep -Seconds 5
    }
    throw "SSH to $Ip did not become ready."
}

function Invoke-Remote([string]$Ip, [string]$RemoteCommand) {
    $user = if ($script:Cfg["SSH_USER"]) { $script:Cfg["SSH_USER"] } else { "root" }
    $sshArgs = Get-SshArgs $Ip
    & ssh @sshArgs "$user@$Ip" $RemoteCommand
    if ($LASTEXITCODE -ne 0) { throw "Remote command failed: $RemoteCommand" }
}

function Get-LatestCompleteGtfsFiles {
    $files = @()
    foreach ($feed in @("hsl", "entur-sky", "mbta")) {
        $dir = Join-Path $repoRoot "deploy\demo\data\gtfs\$feed"
        if (-not (Test-Path -LiteralPath $dir)) {
            throw "Missing $dir. Prepare live GTFS first."
        }
        $newest = $null
        $newestStamp = [datetime]::MinValue
        foreach ($zip in Get-ChildItem -LiteralPath $dir -Filter "*.zip") {
            $sha = "$($zip.FullName).sha256"
            if (-not (Test-Path -LiteralPath $sha) -or ((Get-Item -LiteralPath $sha).Length -eq 0)) {
                continue
            }
            $stamp = [datetime]::MinValue
            if (-not [datetime]::TryParseExact(
                    $zip.BaseName,
                    "yyyy-MM-dd'T'HHmm'Z'",
                    [cultureinfo]::InvariantCulture,
                    [globalization.DateTimeStyles]::None,
                    [ref]$stamp)) {
                continue
            }
            if ($null -eq $newest -or $stamp -gt $newestStamp) {
                $newest = $zip
                $newestStamp = $stamp
            }
        }
        if ($null -eq $newest) {
            throw "No complete GTFS snapshot under $dir. Prepare live GTFS first."
        }
        $files += "deploy/demo/data/gtfs/$feed/$($newest.Name)"
        $files += "deploy/demo/data/gtfs/$feed/$($newest.Name).sha256"
    }
    return $files
}

function Send-Payload([string]$Ip, [switch]$IncludeBuildContext) {
    $user = if ($script:Cfg["SSH_USER"]) { $script:Cfg["SSH_USER"] } else { "root" }
    $sshArgs = Get-SshArgs $Ip
    $bundle = Join-Path $repoRoot "artifacts\eta-city-experiment\onnx-v2-entur60"
    $required = @(
        (Join-Path $repoRoot "deploy\demo\web-dist\index.html"),
        (Join-Path $bundle "model.onnx"),
        (Join-Path $bundle "onnx-manifest.json"),
        (Join-Path $bundle "feature-schema.json"),
        (Join-Path $bundle "training-manifest.json")
    )
    foreach ($path in $required) {
        if (-not (Test-Path -LiteralPath $path)) {
            throw "Missing $path. Prepare live GTFS, the web build and the ETA bundle first."
        }
    }
    $gtfsFiles = @(Get-LatestCompleteGtfsFiles)

    Invoke-Remote $Ip "mkdir -p /opt/transitpulse/artifacts/eta-city-experiment/onnx-v2-entur60 /opt/transitpulse/deploy/demo"
    $tar = Join-Path $env:TEMP "transitpulse-demo-payload.tar"
    if (Test-Path -LiteralPath $tar) { Remove-Item -LiteralPath $tar -Force }
    Push-Location $repoRoot
    try {
        $tarArgs = @(
            "-cf", $tar,
            "--exclude", "deploy/demo/.env",
            "--exclude", "deploy/demo/data",
            "--exclude", "**/bin",
            "--exclude", "**/obj"
        )
        if ($IncludeBuildContext) {
            $tarArgs += @(
                "src",
                "Directory.Build.props",
                "Directory.Packages.props",
                "global.json",
                "TransitPulse.slnx"
            )
        }
        $tarArgs += @("deploy/demo", "deploy/timeweb/host")
        & tar @tarArgs
        if ($LASTEXITCODE -ne 0) { throw "tar failed." }
        & tar -rf $tar @gtfsFiles
        if ($LASTEXITCODE -ne 0) { throw "tar of the current GTFS snapshots failed." }
    }
    finally {
        Pop-Location
    }

    $scpArgs = Get-SshArgs $Ip
    & scp @scpArgs $tar "${user}@${Ip}:/tmp/transitpulse-demo-payload.tar"
    if ($LASTEXITCODE -ne 0) { throw "scp of the payload failed." }
    Invoke-Remote $Ip "tar -xf /tmp/transitpulse-demo-payload.tar -C /opt/transitpulse && rm /tmp/transitpulse-demo-payload.tar"

    foreach ($name in @("model.onnx", "onnx-manifest.json", "feature-schema.json", "training-manifest.json")) {
        $local = Join-Path $bundle $name
        & scp @scpArgs $local "${user}@${Ip}:/opt/transitpulse/artifacts/eta-city-experiment/onnx-v2-entur60/$name"
        if ($LASTEXITCODE -ne 0) { throw "scp of $name failed." }
    }
}

function Reset-DemoDataVolumes([string]$Ip) {
    # Keep Caddy certificates. Wiping them forces a new Let's Encrypt issue on every start.
    Invoke-Remote $Ip "cd /opt/transitpulse && docker compose -f deploy/demo/docker-compose.yml -f deploy/demo/docker-compose.public.yml --env-file deploy/demo/.env down && (docker volume rm -f transitpulse-demo_demo-postgres transitpulse-demo_demo-redis transitpulse-demo_demo-redpanda || true)"
}

function Save-CaddyVolumes([string]$Ip) {
    # Stop deletes the VM. Keep a local copy so the next bake can reuse the certificate.
    $user = if ($script:Cfg["SSH_USER"]) { $script:Cfg["SSH_USER"] } else { "root" }
    New-Item -ItemType Directory -Force -Path $caddyBackupDir | Out-Null
    Invoke-Remote $Ip "mkdir -p /tmp/caddy-backup && tar czf /tmp/caddy-backup/caddy-data.tgz -C /var/lib/docker/volumes/transitpulse-demo_caddy-data/_data . && tar czf /tmp/caddy-backup/caddy-config.tgz -C /var/lib/docker/volumes/transitpulse-demo_caddy-config/_data ."
    $scpArgs = Get-SshArgs $Ip
    foreach ($name in @("caddy-data.tgz", "caddy-config.tgz")) {
        & scp @scpArgs "${user}@${Ip}:/tmp/caddy-backup/$name" (Join-Path $caddyBackupDir $name)
        if ($LASTEXITCODE -ne 0) { throw "scp of $name failed." }
    }
    Write-Host "Saved Caddy certificate volumes to $caddyBackupDir"
}

function Restore-CaddyVolumes([string]$Ip) {
    $dataArchive = Join-Path $caddyBackupDir "caddy-data.tgz"
    $configArchive = Join-Path $caddyBackupDir "caddy-config.tgz"
    if (-not (Test-Path -LiteralPath $dataArchive) -or -not (Test-Path -LiteralPath $configArchive)) {
        Write-Host "No local Caddy certificate backup. A domain host will request a new certificate."
        return
    }

    $user = if ($script:Cfg["SSH_USER"]) { $script:Cfg["SSH_USER"] } else { "root" }
    $scpArgs = Get-SshArgs $Ip
    Invoke-Remote $Ip "mkdir -p /tmp/caddy-backup"
    foreach ($name in @("caddy-data.tgz", "caddy-config.tgz")) {
        & scp @scpArgs (Join-Path $caddyBackupDir $name) "${user}@${Ip}:/tmp/caddy-backup/$name"
        if ($LASTEXITCODE -ne 0) { throw "scp of $name failed." }
    }
    # Restore before Caddy starts. An empty volume would make Let's Encrypt issue again.
    Invoke-Remote $Ip "docker volume create transitpulse-demo_caddy-data >/dev/null && docker volume create transitpulse-demo_caddy-config >/dev/null && tar xzf /tmp/caddy-backup/caddy-data.tgz -C /var/lib/docker/volumes/transitpulse-demo_caddy-data/_data && tar xzf /tmp/caddy-backup/caddy-config.tgz -C /var/lib/docker/volumes/transitpulse-demo_caddy-config/_data && rm -rf /tmp/caddy-backup"
    Write-Host "Restored Caddy certificate volumes from $caddyBackupDir"
}

function Remove-DemoServer([int]$Id) {
    try {
        Invoke-Timeweb DELETE "/api/v1/servers/$Id" | Out-Null
    }
    catch {
        throw "Delete of server $Id failed. If Timeweb asked for a confirmation code, create a token that can delete services without a code. $($_.Exception.Message)"
    }
    for ($i = 0; $i -lt 30; $i++) {
        try {
            $null = Get-Server $Id
        }
        catch {
            Write-Host "Server $Id is gone."
            return
        }
        Start-Sleep -Seconds 5
    }
    throw "Server $Id is still present after delete. It continues to bill until it is removed."
}

function Wait-Health([string]$Url) {
    for ($i = 0; $i -lt 60; $i++) {
        try {
            $response = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 8
            if ($response.StatusCode -eq 200 -and $response.Content -match "Healthy") {
                Write-Host "Health OK: $Url"
                return
            }
        }
        catch {
            Write-Host "Waiting for $Url"
        }
        Start-Sleep -Seconds 10
    }
    throw "Health check failed: $Url"
}

function Get-PublicUrl([string]$Ip) {
    $hostName = [string]$script:Cfg["PUBLIC_HOST"]
    if ([string]::IsNullOrWhiteSpace($hostName) -or $hostName -eq ":80") {
        return "http://$Ip"
    }
    return "https://$hostName"
}

function New-DemoServer {
    param(
        [string]$Name,
        [string]$ImageId,
        [string]$OsId
    )
    $preset = [int](Require-Setting $script:Cfg "TIMEWEB_PRESET_ID")
    $body = @{
        name = $Name
        preset_id = $preset
        availability_zone = $(if ($script:Cfg["TIMEWEB_AVAILABILITY_ZONE"]) { $script:Cfg["TIMEWEB_AVAILABILITY_ZONE"] } else { "ams-1" })
        network = @{}
    }
    if ($ImageId) { $body.image_id = $ImageId }
    elseif ($OsId) { $body.os_id = [int]$OsId }
    else { throw "Need TIMEWEB_IMAGE_ID or TIMEWEB_OS_ID." }

    $publicIp = [string]$script:Cfg["TIMEWEB_PUBLIC_IP"]
    if ($publicIp) { $body.network.floating_ip = $publicIp }
    else { $body.network.floating_ip = "create_ip" }

    $sshKey = [string]$script:Cfg["TIMEWEB_SSH_KEY_ID"]
    if ($sshKey) { $body.ssh_keys_ids = @([int]$sshKey) }

    $created = Invoke-Timeweb POST "/api/v1/servers" $body
    return $created.server
}

function Assert-Apply([string]$Action) {
    if (-not $Apply) {
        Write-Host "$Action spends money or deletes a VM. Re-run with -Apply after you approve that action."
        exit 2
    }
}

$needsToken = $Command -in @("presets", "os", "account", "bake", "capture", "start", "stop", "status")
if ($needsToken) {
    $script:Cfg = Read-DotEnv $envFile
    $script:Token = Require-Setting $script:Cfg "TIMEWEB_TOKEN"
}

switch ($Command) {
    "presets" {
        $presets = (Invoke-Timeweb GET "/api/v1/presets/servers").server_presets
        $presets |
            Where-Object { $_.location -match "nl" -or $_.description -match "NL-80" -or $_.name -match "NL-80" } |
            Select-Object id, description, location, cpu, ram, disk, price |
            Format-Table -AutoSize
    }
    "os" {
        $images = (Invoke-Timeweb GET "/api/v1/os/servers").servers_os
        $images |
            Where-Object { $_.name -match "ubuntu" -or $_.family -match "ubuntu" } |
            Select-Object id, name, version |
            Format-Table -AutoSize
    }
    "account" {
        $finances = (Invoke-Timeweb GET "/api/v1/account/finances").finances
        $account = (Invoke-Timeweb GET "/api/v1/account/status").status
        Write-Host ("balance={0} {1} hours_left={2} hourly_fee={3} monthly_fee={4} total_paid={5}" -f `
            $finances.balance, $finances.currency, $finances.hours_left, $finances.hourly_fee, $finances.monthly_fee, $finances.total_paid)
        Write-Host ("blocked={0} permanent_blocked={1}" -f $account.is_blocked, $account.is_permanent_blocked)
        $servers = @((Invoke-Timeweb GET "/api/v1/servers").servers)
        if ($servers.Count -eq 0) {
            Write-Host "No servers."
        }
        else {
            $servers | ForEach-Object {
                Write-Host ("server {0} name={1} status={2}" -f $_.id, $_.name, $_.status)
            }
        }
    }
    "status" {
        $state = Read-State
        if (-not $state) {
            Write-Host "No local session state. The VM may still exist in the Timeweb panel."
            break
        }
        $server = Get-Server ([int]$state.serverId)
        $ip = Get-ServerIpv4 $server
        Write-Host ("server {0} status={1} ip={2}" -f $server.id, $server.status, $ip)
        if ($ip) { Write-Host ("URL {0}" -f (Get-PublicUrl $ip)) }
    }
    "bake" {
        Assert-Apply "bake"
        $name = "$(if ($script:Cfg['SERVER_NAME']) { $script:Cfg['SERVER_NAME'] } else { 'transitpulse-demo' })-bake"
        $osId = Require-Setting $script:Cfg "TIMEWEB_OS_ID"
        Write-Host "Creating bake server $name"
        $server = New-DemoServer -Name $name -OsId $osId
        Write-State @{ serverId = $server.id; role = "bake" }
        $ready = Wait-ServerOn ([int]$server.id)
        $ip = Get-ServerIpv4 $ready
        Wait-Ssh $ip
        Send-Payload $ip -IncludeBuildContext
        Invoke-Remote $ip "chmod +x /opt/transitpulse/deploy/timeweb/host/*.sh"
        Invoke-Remote $ip "bash /opt/transitpulse/deploy/timeweb/host/install.sh"
        $publicHost = if ($script:Cfg["PUBLIC_HOST"]) { $script:Cfg["PUBLIC_HOST"] } else { ":80" }
        Invoke-Remote $ip "bash /opt/transitpulse/deploy/timeweb/host/write-env.sh '$publicHost'"
        Invoke-Remote $ip "cd /opt/transitpulse && docker compose -f deploy/demo/docker-compose.yml -f deploy/demo/docker-compose.public.yml --env-file deploy/demo/.env build"
        Restore-CaddyVolumes $ip
        Invoke-Remote $ip "systemctl enable --now transitpulse-demo.service"
        $url = Get-PublicUrl $ip
        $health = if ($url.StartsWith("https://")) { "$url/health" } else { "http://$ip/health" }
        Wait-Health $health
        Write-Host "Bake server is up at $url"
        Write-Host "Check the map, then run: .\session.ps1 capture -Apply"
        Write-Host "Put this address into TIMEWEB_PUBLIC_IP if you want the same URL next time: $ip"
    }
    "capture" {
        Assert-Apply "capture"
        $state = Read-State
        if (-not $state) { throw "No bake server in .state.json." }
        $server = Get-Server ([int]$state.serverId)
        $disk = @($server.disks) | Where-Object { $_.is_system -eq $true } | Select-Object -First 1
        if (-not $disk) { $disk = @($server.disks) | Select-Object -First 1 }
        if (-not $disk) { throw "Server $($server.id) has no disk id in the API response." }

        Write-Host "Stopping the stack before the image capture"
        $ip = Get-ServerIpv4 $server
        if ($ip) {
            try { Invoke-Remote $ip "systemctl stop transitpulse-demo.service" } catch { Write-Host $_ }
            # Build cache is unused at runtime and would otherwise stay in the saved image.
            Invoke-Remote $ip "docker builder prune -af"
            Reset-DemoDataVolumes $ip
            Save-CaddyVolumes $ip
        }

        $image = Invoke-Timeweb POST "/api/v1/images" @{
            disk_id = [int]$disk.id
            name = "transitpulse-demo"
        }
        $imageId = [string]$image.image.id
        Write-Host "Image $imageId is being created"
        for ($i = 0; $i -lt 40; $i++) {
            $current = (Invoke-Timeweb GET "/api/v1/images/$imageId").image
            Write-Host ("image status={0} size={1}" -f $current.status, $current.size)
            if ($current.status -in @("created", "ready", "active")) { break }
            if ($i -eq 39) { throw "Image $imageId did not finish." }
            Start-Sleep -Seconds 15
        }

        Remove-DemoServer ([int]$server.id)
        Remove-Item -LiteralPath $stateFile -Force
        Write-Host "Bake server deleted. Set TIMEWEB_IMAGE_ID=$imageId"
        if ($ip -and $script:Cfg["KEEP_PUBLIC_IP"] -ne "false") {
            Write-Host "Public IP left on the account: $ip. It is billed while it exists."
            Write-Host "Set TIMEWEB_PUBLIC_IP=$ip before the next start."
        }
    }
    "start" {
        Assert-Apply "start"
        $existing = Read-State
        if ($existing) {
            throw "A session is already recorded for server $($existing.serverId). Run status or stop first."
        }
        $imageId = Require-Setting $script:Cfg "TIMEWEB_IMAGE_ID"
        $name = if ($script:Cfg["SERVER_NAME"]) { $script:Cfg["SERVER_NAME"] } else { "transitpulse-demo" }
        $server = New-DemoServer -Name $name -ImageId $imageId
        Write-State @{ serverId = $server.id; role = "session" }
        $ready = Wait-ServerOn ([int]$server.id)
        $ip = Get-ServerIpv4 $ready
        Wait-Ssh $ip
        # The saved image may predate this payload. Copy the current runtime files, then start clean data volumes.
        Send-Payload $ip
        Invoke-Remote $ip "chmod +x /opt/transitpulse/deploy/timeweb/host/*.sh"
        Invoke-Remote $ip "command -v python3 >/dev/null || (apt-get update && DEBIAN_FRONTEND=noninteractive apt-get install -y python3)"
        $publicHost = if ($script:Cfg["PUBLIC_HOST"]) { $script:Cfg["PUBLIC_HOST"] } else { ":80" }
        Invoke-Remote $ip "sed -i 's/^PUBLIC_HOST=.*/PUBLIC_HOST=$publicHost/' /opt/transitpulse/deploy/demo/.env"
        Invoke-Remote $ip "docker builder prune -af"
        Reset-DemoDataVolumes $ip
        Invoke-Remote $ip "systemctl restart transitpulse-demo.service"
        $url = Get-PublicUrl $ip
        $health = if ($url.StartsWith("https://")) { "$url/health" } else { "http://$ip/health" }
        Wait-Health $health
        Write-Host "Demo URL: $url"
    }
    "stop" {
        Assert-Apply "stop"
        $state = Read-State
        if (-not $state) { throw "No local session state. Refusing to guess which server to delete." }
        $server = Get-Server ([int]$state.serverId)
        $ip = Get-ServerIpv4 $server
        if ($ip) { Save-CaddyVolumes $ip }
        $floatingIds = @()
        foreach ($network in @($server.networks)) {
            foreach ($address in @($network.ips)) {
                if ($address.id) { $floatingIds += [string]$address.id }
            }
        }
        Remove-DemoServer ([int]$server.id)
        if ($script:Cfg["KEEP_PUBLIC_IP"] -eq "false") {
            foreach ($floatingId in $floatingIds) {
                Invoke-Timeweb DELETE "/api/v1/floating-ips/$floatingId" | Out-Null
            }
            Write-Host "Server and public IP deleted."
        }
        else {
            Write-Host "Server deleted. Public IP kept: $ip"
        }
        Remove-Item -LiteralPath $stateFile -Force
    }
}
