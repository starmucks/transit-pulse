# Timeweb on-demand demo

Public demo host for [ADR-0022](adr/0022-run-the-public-demo-live-and-refresh-gtfs-on-start.md).
The stack is the local [demo Compose](demo-compose.md) plus
[`deploy/demo/docker-compose.public.yml`](../deploy/demo/docker-compose.public.yml).
The public map is live. Bake and every Start download the current GTFS zips and
stop if today is not covered. Training and the full archive stay on the PC.

Timeweb bills every existing server, including a server that is powered off.
Panel **Start / Stop** does not end the charge. **Start** in this runbook creates a VM
from a saved image. **Stop** deletes that VM. The image stays on the account.

Do not create, capture or delete a paid server until that action is explicitly approved.

Timeweb counts every cloud-server create in a rolling day, including VMs that were
already deleted. After three creates, the fourth create needs a full month of that
tariff on the account balance. Otherwise the new VM stays `no_paid` and never gets
an IP. The limit resets automatically after 24 hours. Bake and every Start each
count as one create. Confirmed by Timeweb support on 2026-12-27.

## Tariff

Use Amsterdam **Premium NL-80**: 4 vCPU, 8 GB RAM, 80 GB NVMe, 1 Gbit/s.
The local stack currently keeps about 3.6 GB in containers, and the Compose caps sum to
about 6.75 GB. The runbook therefore asks for at least 6 GB. NL-50 has 4 GB and is too small.
NL-100 works and costs more.

Checked on 2026-12-22 against the [Europe price list](https://timeweb.cloud/services/servers-europe)
and the [calculator](https://timeweb.cloud/prices):

| Item | Price |
|---|---|
| NL-80 without public IPv4 | 6,800 ₽ / month |
| Public IPv4 | 200 ₽ / month |
| NL-80 with the storefront IPv4 switch on | 7,000 ₽ / month |
| Hour while that VM exists | about 7,000 / 720 ≈ **9.7 ₽** |
| Saved image | 4 ₽ / GB / month |
| NL-50 with IPv4, for comparison | 3,840 ₽ / month, 4 GB RAM |

Leave automatic backups off. The calculator prices them at 6 ₽ per GB of disk.
Do not use a Russian location for this host.

Idle cost is the image plus the public IPv4 if that address is kept for a stable URL.
A 20 GB image is about 80 ₽ / month. Keeping the IPv4 adds 200 ₽ / month.
Deleting the IPv4 drops the idle bill to the image only, and the next Start gets a new address.

Example session costs, using the 7,000 ₽ storefront price:

| Use | Approximate charge |
|---|---|
| 2-hour session | about 20 ₽ |
| 8 hours in a month | about 80 ₽ |
| Idle month with image and kept IPv4 | about 280–320 ₽ |
| NL-80 left created for a whole month | 7,000 ₽ |

The first bake is a few hours of the same hourly rate, then the bake VM is deleted.
Confirm the order form before paying: the storefront switch includes IPv4 by default.

## One-time setup

1. Create a Timeweb API token that can delete services without a confirmation code.
2. Add an SSH key in the panel.
3. Copy `deploy/timeweb/.env.example` to `deploy/timeweb/.env` and fill the token.
4. From `deploy/timeweb`, list ids:

```powershell
.\session.ps1 presets
.\session.ps1 os
```

5. Put the NL-80 preset id, an Ubuntu 24.04 OS id and the SSH key id into `.env`.
6. Prepare the local demo payload: current GTFS from `prepare-golden.ps1`, `web` build into `deploy/demo/web-dist`,
   and the ETA files `model.onnx`, `onnx-manifest.json`, `feature-schema.json`,
   `training-manifest.json` under `artifacts/eta-city-experiment/onnx-v2-entur60`.
7. Point a domain A record at the public IPv4 before expecting HTTPS.
   Until then leave `PUBLIC_HOST=:80`.

## Bake, then capture

These commands create a paid VM. Pass `-Apply` only after approval.

```powershell
cd deploy/timeweb
.\session.ps1 bake -Apply
```

`bake` creates an Ubuntu VM, copies the build context and runtime files, installs Docker,
builds the images and starts the unit. The copy skips local `bin`/`obj` folders and keeps
only the newest complete GTFS zip of each feed. If `deploy/timeweb/caddy-backup` holds a
saved Caddy certificate, bake restores those volumes before the unit starts so the host
does not request a new Let's Encrypt certificate. Start downloads GTFS, checks that today
is covered, then waits for `/health`. Open the printed URL and check the live map.

```powershell
.\session.ps1 capture -Apply
```

`capture` stops the stack, drops the unused Docker build cache and demo data volumes,
keeps the Caddy certificate volumes, saves a local copy of those volumes, creates an image
of the system disk, deletes the bake VM and leaves the public IPv4 on the account when
`KEEP_PUBLIC_IP=true`.
Write the printed image id to `TIMEWEB_IMAGE_ID` and the IPv4 to `TIMEWEB_PUBLIC_IP`.
If `PUBLIC_HOST` is a domain, set its A record to that IPv4.

The image size is the disk space that was allocated, and Timeweb bills 4 ₽ per GB.
That billed size does not shrink after files are deleted. Measure it in the panel after the first capture.
A later bake starts from clean Ubuntu, copies only the slim payload, and capture prunes the build cache
so a replacement image does not grow from leftover `bin`/`obj`, old GTFS zips or BuildKit layers.

## Session

```powershell
.\session.ps1 start -Apply
.\session.ps1 status
.\session.ps1 stop -Apply
```

`start` creates NL-80 from `TIMEWEB_IMAGE_ID`, attaches `TIMEWEB_PUBLIC_IP` when set,
copies the current runtime files, clears the demo data volumes, refreshes GTFS and waits until
`/health` is healthy. Runtime files are Compose, Caddy, the web build, host scripts,
the newest local GTFS snapshot of each feed and the ETA bundle. Start keeps the Caddy
certificate volumes and leaves only the newest complete GTFS zip of each feed.
Start does not rebuild the images; a code change needs a new bake. The saved unit starts Compose on boot.
Session files disappear with the VM. The saved image changes only after a new capture.

`stop` saves the Caddy certificate volumes locally, then deletes the VM recorded in
`.state.json`. It does not use the panel power button.
With `KEEP_PUBLIC_IP=true` the address remains and keeps billing at 200 ₽ / month.
Set `KEEP_PUBLIC_IP=false` only when the next session may use a new address.

If `start` or `stop` returns a confirmation hash, the token is not allowed to delete
services without a code. Create a token with that permission and repeat Stop.
A VM left in the panel continues to bill.

If create returns `no_paid` and the account is not blocked, check the 24-hour create
limit above before topping up. Three earlier creates that day, including deleted
bake or session VMs, make the next create require a month of NL-80 on the balance.

## What the public host exposes

Caddy listens on 80 and 443. Kafka port 19092 is not published.
Grafana and the telemetry overlay stay off this host.
Database passwords are generated on the host in `deploy/demo/.env`.
