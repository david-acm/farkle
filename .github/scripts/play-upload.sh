#!/usr/bin/env bash
#
# Store release (#340): upload a signed .aab to a Google Play track via the Android Publisher API
# (v3 "edits" workflow: insert an edit → upload the bundle → set the track's release → commit).
#
# Called directly with curl rather than through a marketplace action so (a) the only credential is a
# short-lived OAuth access token minted by google-github-actions/auth from GitHub OIDC (Workload
# Identity Federation — no service-account key exists anywhere), and (b) the sequence is a small,
# tested script (tests/scripts/mobile-release.test.sh) instead of a third-party dependency.
#
# Inputs (env):
#   ACCESS_TOKEN    required — OAuth token with the androidpublisher scope
#   PACKAGE_NAME    required — the applicationId (com.davidacm.hotdice)
#   AAB             required — path to the signed .aab
#   TRACK           optional — default: internal
#   RELEASE_STATUS  optional — completed (default) | draft. `draft` is required while the Play app
#                              itself is still a draft (never rolled out); see the runbook.
#   RELEASE_NAME    optional — shown in the Play Console; default: Play's (the version name)
#
# Output: version_code=<n> on stdout and $GITHUB_OUTPUT.
#
set -euo pipefail

: "${ACCESS_TOKEN:?ACCESS_TOKEN is required}"
: "${PACKAGE_NAME:?PACKAGE_NAME is required}"
: "${AAB:?AAB is required}"
TRACK="${TRACK:-internal}"
RELEASE_STATUS="${RELEASE_STATUS:-completed}"
RELEASE_NAME="${RELEASE_NAME:-}"

readonly API="https://androidpublisher.googleapis.com/androidpublisher/v3/applications/$PACKAGE_NAME"
readonly UPLOAD_API="https://androidpublisher.googleapis.com/upload/androidpublisher/v3/applications/$PACKAGE_NAME"

die() { echo "::error title=Google Play upload::$*" >&2; exit 1; }

case "$RELEASE_STATUS" in completed|draft) ;; *) die "RELEASE_STATUS must be completed or draft, got '$RELEASE_STATUS'" ;; esac
[[ "$TRACK" =~ ^[A-Za-z0-9:_-]+$ ]] || die "invalid TRACK '$TRACK'"
[[ "$PACKAGE_NAME" =~ ^[A-Za-z0-9_.]+$ ]] || die "invalid PACKAGE_NAME '$PACKAGE_NAME'"
[ -f "$AAB" ] || die "bundle not found: $AAB"

# The token goes in a header file so it never appears in a process listing or in `set -x` output.
auth_header="$(mktemp)"
chmod 600 "$auth_header"
printf 'Authorization: Bearer %s\n' "$ACCESS_TOKEN" > "$auth_header"

edit_id=""
cleanup() {
  local rc=$?
  if [ "$rc" -ne 0 ] && [ -n "$edit_id" ]; then
    echo "Abandoning edit $edit_id"
    curl -sS -X DELETE -H "@$auth_header" "$API/edits/$edit_id" >/dev/null 2>&1 || true
  fi
  rm -f "$auth_header"
  exit "$rc"
}
trap cleanup EXIT

api() { # api <METHOD> <URL> [curl args...] — prints the body; on HTTP error prints Play's message and fails
  local method="$1" url="$2"; shift 2
  local body
  if ! body="$(curl -sS --fail-with-body --retry 3 --retry-delay 5 -X "$method" -H "@$auth_header" "$@" "$url")"; then
    echo "::error title=Google Play upload::$method ${url#https://androidpublisher.googleapis.com} failed: $(jq -r '.error.message // .' <<<"$body" 2>/dev/null || echo "$body")" >&2
    return 1
  fi
  printf '%s' "$body"
}

edit_id="$(api POST "$API/edits" | jq -r '.id')"
[ -n "$edit_id" ] && [ "$edit_id" != "null" ] || die "Play did not return an edit id"
echo "Opened edit $edit_id"

version_code="$(api POST "$UPLOAD_API/edits/$edit_id/bundles?uploadType=media" \
  -H "Content-Type: application/octet-stream" --data-binary "@$AAB" --max-time 900 | jq -r '.versionCode')"
[[ "$version_code" =~ ^[0-9]+$ ]] || die "Play did not return a versionCode for the uploaded bundle"
echo "Uploaded bundle: versionCode $version_code"

release="$(jq -cn --arg vc "$version_code" --arg status "$RELEASE_STATUS" --arg name "$RELEASE_NAME" \
  '{versionCodes: [$vc], status: $status} + (if $name == "" then {} else {name: $name} end)')"
track_body="$(jq -cn --arg track "$TRACK" --argjson release "$release" '{track: $track, releases: [$release]}')"
api PUT "$API/edits/$edit_id/tracks/$TRACK" -H "Content-Type: application/json" --data "$track_body" >/dev/null
echo "Track '$TRACK' → versionCode $version_code ($RELEASE_STATUS)"

api POST "$API/edits/$edit_id:commit" >/dev/null
edit_id=""   # committed — nothing to abandon
echo "Committed: versionCode $version_code is on the '$TRACK' track"

echo "version_code=$version_code"
[ -n "${GITHUB_OUTPUT:-}" ] && echo "version_code=$version_code" >> "$GITHUB_OUTPUT"
exit 0
