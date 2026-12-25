#!/usr/bin/env bash
# Create deploy/demo/.env with random passwords when the public host has none.
set -euo pipefail

root=/opt/transitpulse/deploy/demo
env_file="${root}/.env"
public_host="${1:-:80}"

if [[ -f "${env_file}" ]]; then
  echo "Keeping existing ${env_file}"
  exit 0
fi

postgres="$(openssl rand -hex 16)"
redis="$(openssl rand -hex 16)"

cat > "${env_file}" <<EOF
POSTGRES_PASSWORD=${postgres}
REDIS_PASSWORD=${redis}
PUBLIC_HOST=${public_host}
EOF
chmod 600 "${env_file}"
echo "Wrote ${env_file}"
