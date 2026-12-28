#!/usr/bin/env bash
# Download the current static schedules for the public demo and refuse to start
# when today's local service date is missing from any feed.
set -euo pipefail

root=${GTFS_DIR:-/opt/transitpulse/deploy/demo/data/gtfs}
checker=/opt/transitpulse/deploy/demo/check-gtfs-coverage.py
feeds=(
  "hsl https://infopalvelut.storage.hsldev.com/gtfs/hsl.zip"
  "mbta https://cdn.mbta.com/MBTA_GTFS.zip"
  "entur-sky https://storage.googleapis.com/marduk-production/outbound/gtfs/rb_sky-aggregated-gtfs.zip"
)

if [[ ! -f "${checker}" ]]; then
  echo "Missing ${checker}" >&2
  exit 1
fi

failed=0
for entry in "${feeds[@]}"; do
  read -r feed url <<< "${entry}"
  dir="${root}/${feed}"
  mkdir -p "${dir}"
  tmp="${dir}/.download"
  echo "${feed}: downloading ${url}"
  rm -f "${tmp}"
  if ! curl -sS --fail -L --retry 5 --retry-all-errors --retry-delay 5 --connect-timeout 30 --max-time 1800 -o "${tmp}" "${url}"; then
    echo "${feed}: download failed; keeping the previous snapshot if it still covers today" >&2
    rm -f "${tmp}"
    failed=1
    continue
  fi
  if ! python3 -c 'import sys, zipfile; sys.exit(1 if zipfile.ZipFile(sys.argv[1]).testzip() else 0)' "${tmp}"; then
    echo "${feed}: downloaded file is not a valid zip" >&2
    rm -f "${tmp}"
    failed=1
    continue
  fi
  stamp=$(date -u +%Y-%m-%dT%H%MZ)
  mv "${tmp}" "${dir}/${stamp}.zip"
  (cd "${dir}" && sha256sum "${stamp}.zip" > "${stamp}.zip.sha256")
  echo "${feed}: saved ${stamp}.zip ($(stat -c %s "${dir}/${stamp}.zip") bytes)"
done

python3 "${checker}" "${root}"
status=$?
if [[ "${status}" -ne 0 ]]; then
  exit "${status}"
fi
if [[ "${failed}" -ne 0 ]]; then
  echo "A download failed, but the snapshots already on disk still cover today." >&2
fi

# Keep only the newest complete zip of each feed. Older copies stay unused and
# would otherwise accumulate on a reused disk.
for entry in "${feeds[@]}"; do
  read -r feed _url <<< "${entry}"
  dir="${root}/${feed}"
  newest=""
  shopt -s nullglob
  for zip in "${dir}"/*.zip; do
    sha="${zip}.sha256"
    [[ -s "${sha}" ]] || continue
    base=$(basename "${zip}" .zip)
    [[ "${base}" =~ ^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{4}Z$ ]] || continue
    if [[ -z "${newest}" || "${base}" > "${newest}" ]]; then
      newest="${base}"
    fi
  done
  [[ -n "${newest}" ]] || continue
  for zip in "${dir}"/*.zip; do
    base=$(basename "${zip}" .zip)
    if [[ "${base}" != "${newest}" ]]; then
      rm -f "${zip}" "${zip}.sha256"
      echo "${feed}: removed old snapshot ${base}.zip"
    fi
  done
  rm -f "${dir}/.download"
  shopt -u nullglob
done
