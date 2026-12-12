#!/usr/bin/env bash
#
# Post-deploy readiness gate (#231/#235, shared with the mobile smoke in #345): poll the deployed
# app's /health/ready until it answers 2xx, so a smoke never drives a half-rolled revision whose
# dependencies are still reconnecting. /health/ready includes the dependency checks tagged "ready",
# so it goes 200 only once the web app AND its database are live. Fails with a clear message if the
# environment never settles.
#
# Inputs (env):
#   BASE_URL                required — the deployed app, http(s)://host[:port][/]
#   READY_TIMEOUT_SECONDS   optional — default 240
#   READY_INTERVAL_SECONDS  optional — default 5
#
# Tested with a stubbed curl in tests/scripts/post-deploy.test.sh.
#
set -uo pipefail

BASE_URL="${BASE_URL:-}"
TIMEOUT="${READY_TIMEOUT_SECONDS:-240}"
INTERVAL="${READY_INTERVAL_SECONDS:-5}"

[[ "$BASE_URL" =~ ^https?://[A-Za-z0-9.-]+(:[0-9]+)?/?$ ]] \
  || { echo "::error title=Readiness gate::BASE_URL must be http(s)://host[:port], got '$BASE_URL'"; exit 1; }
[[ "$TIMEOUT" =~ ^[0-9]+$ && "$INTERVAL" =~ ^[0-9]+$ ]] \
  || { echo "::error title=Readiness gate::READY_TIMEOUT_SECONDS and READY_INTERVAL_SECONDS must be whole seconds"; exit 1; }

url="${BASE_URL%/}/health/ready"
deadline=$(( $(date -u +%s) + TIMEOUT ))
until curl -fsS -o /dev/null --max-time 10 "$url"; do
  if [ "$(date -u +%s)" -ge "$deadline" ]; then
    echo "::error title=Deployment not ready::Deployment not ready (${url}) after ${TIMEOUT}s — aborting smoke."
    exit 1
  fi
  echo "Not ready yet; retrying in ${INTERVAL}s..."
  sleep "$INTERVAL"
done
echo "Deployment is ready (${url})."
