# Replay on kind

This chart runs one short HSL replay in a disposable namespace. It checks Kubernetes
packaging for Stage 8. The [public demo](../demo/README.md) still uses Compose under ADR-0016.

## Run locally

Use an x86-64 Linux Docker engine, the .NET SDK from global.json, Node 24, Python 3.10+,
kind 0.33.0, kubectl 1.36 and Helm 4.3.3 on PATH. From the repository root run

```sh
npm --prefix web ci
npm --prefix web run build
python deploy/helm/smoke.py
```

The [CI job](../../.github/workflows/ci.yml) runs the same check. The script lints the chart,
publishes the four services for the .NET runtime and packages the
[tram 9 fixture](../../tests/TransitPulse.Replay.Tests/Fixtures/hsl-tram-9-hour/README.md)
with a GTFS snapshot and checksum. The separate AOT job covers the native Ingestor.
The web image uses the demo Caddyfile. Both local image tags
(`transitpulse/replay:smoke` and `transitpulse/web:smoke`) are replaced on each build.

The script creates a single-node kind cluster with its own temporary kubeconfig.
It ignores inherited `HELM_KUBE*` settings and pins Helm and kubectl to that context.
Docker engines reporting cgroup v1 get a kubelet compatibility setting for this node only.
The script loads the local images, installs the release, waits for the replay Job,
runs Helm tests and uninstalls the release. On failure it prints Pod status, warning
events and up to 50 log lines per container, including the previous instance after a
restart when available. It deletes the cluster on exit, including after test failures.
Docker keeps the build cache and images.

## What passes

Ingestor sends the first five minutes starting at 06:00 UTC on 2026-11-04 without pacing.
Worker imports GTFS and stores stop events from Processor. The test Pod fetches the
web page through Caddy and requires the exact `Healthy` response from `/health`.
This catches the SPA fallback returning HTML with HTTP 200. It then waits for the recorded arrival of
vehicle `40/403` at stop `1171413` through the public API route. The explicit archive
timestamp keeps the query independent of the current date. This check covers event
delivery. ETA model accuracy and browser rendering have separate acceptance checks.

Use a fresh namespace per install. Service names are fixed, access is cluster-internal,
credentials are generated on install and storage is ephemeral. Recreate the release to
repeat a replay. Upgrades, persistent data, public ingress and TLS are outside this chart.
