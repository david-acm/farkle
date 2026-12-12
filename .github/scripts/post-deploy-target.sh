#!/usr/bin/env bash
#
# Mobile post-deploy smoke (#345): decide which deployed URL to drive, or skip.
#
# CD - App Release publishes the URL it rolled as a small `deployed-url` artifact (only when the
# workload was provisioned and the roll happened). A manual dispatch may name a URL instead.
#
# Inputs (env):
#   DISPATCH_URL   optional — a URL given to workflow_dispatch (wins)
#   URL_FILE       optional — path of the downloaded deployed-url.txt (absent → nothing was rolled)
#
# Outputs (`key=value` on stdout and $GITHUB_OUTPUT): run (true|false), base_url
#
set -euo pipefail

DISPATCH_URL="${DISPATCH_URL:-}"
URL_FILE="${URL_FILE:-}"

emit() {
  echo "$1=$2"
  [ -n "${GITHUB_OUTPUT:-}" ] && echo "$1=$2" >> "$GITHUB_OUTPUT"
  return 0
}

url="$DISPATCH_URL"
if [ -z "$url" ] && [ -n "$URL_FILE" ] && [ -f "$URL_FILE" ]; then
  url="$(head -n1 "$URL_FILE" | tr -d '[:space:]')"
fi

if [ -z "$url" ]; then
  echo "::notice title=Mobile post-deploy smoke skipped::No deployed URL — the backend roll did not happen (workload not provisioned, or the roll was skipped). Nothing to validate."
  emit run false
  emit base_url ""
  exit 0
fi

[[ "$url" =~ ^https?://[A-Za-z0-9.-]+(:[0-9]+)?/?$ ]] \
  || { echo "::error title=Mobile post-deploy smoke::not an http(s) app URL: '$url'"; exit 1; }

emit run true
emit base_url "${url%/}"
