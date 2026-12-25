#!/usr/bin/env bash
# Start the public demo stack. Used by systemd and by the first bake.
set -euo pipefail

cd /opt/transitpulse
bash /opt/transitpulse/deploy/timeweb/host/refresh-gtfs.sh
docker compose \
  -f deploy/demo/docker-compose.yml \
  -f deploy/demo/docker-compose.public.yml \
  --env-file deploy/demo/.env \
  up -d

echo "Stack is starting. Health: curl -fsS http://127.0.0.1/health"
