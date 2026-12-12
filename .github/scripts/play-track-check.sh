#!/usr/bin/env bash
#
# Release-channel check (#345): confirm the versionCode just uploaded by play-upload.sh really is on
# the Google Play track (upload != available). Reads the track inside a throwaway edit, which it
# deletes — read-only, it never commits.
#
# Inputs (env):
#   ACCESS_TOKEN     required — OAuth token with the androidpublisher scope (same as the upload)
#   PACKAGE_NAME     required — com.davidacm.hotdice
#   VERSION_CODE     required — the versionCode play-upload.sh reported
#   TRACK            optional — default: internal
#   EXPECTED_STATUS  optional — completed (default) | draft (while the Play app itself is a draft)
#
# Output: release_status=<status> on stdout and $GITHUB_OUTPUT; a line in $GITHUB_STEP_SUMMARY.
# Tested with a stubbed curl in tests/scripts/mobile-release-check.test.sh.
#
set -euo pipefail

: "${ACCESS_TOKEN:?ACCESS_TOKEN is required}"
: "${PACKAGE_NAME:?PACKAGE_NAME is required}"
VERSION_CODE="${VERSION_CODE:-}"
TRACK="${TRACK:-internal}"
EXPECTED_STATUS="${EXPECTED_STATUS:-completed}"

die() { echo "::error title=Play track check::$*" >&2; exit 1; }

[[ "$VERSION_CODE" =~ ^[0-9]+$ ]] || die "VERSION_CODE must be numeric, got '$VERSION_CODE'"
[[ "$TRACK" =~ ^[A-Za-z0-9:_-]+$ ]] || die "invalid TRACK '$TRACK'"
[[ "$PACKAGE_NAME" =~ ^[A-Za-z0-9_.]+$ ]] || die "invalid PACKAGE_NAME '$PACKAGE_NAME'"
case "$EXPECTED_STATUS" in completed|draft) ;; *) die "EXPECTED_STATUS must be completed or draft" ;; esac

readonly API="https://androidpublisher.googleapis.com/androidpublisher/v3/applications/$PACKAGE_NAME"

auth_header="$(mktemp)"
chmod 600 "$auth_header"
printf 'Authorization: Bearer %s\n' "$ACCESS_TOKEN" > "$auth_header"

edit_id=""
cleanup() {
  local rc=$?
  [ -n "$edit_id" ] && curl -sS -X DELETE -H "@$auth_header" "$API/edits/$edit_id" >/dev/null 2>&1
  rm -f "$auth_header"
  exit "$rc"
}
trap cleanup EXIT

api() { # api <METHOD> <URL> — prints the body; on HTTP error prints Play's message and fails
  local body
  if ! body="$(curl -sS --fail-with-body -X "$1" -H "@$auth_header" "$2")"; then
    die "$1 ${2#https://androidpublisher.googleapis.com} failed: $(jq -r '.error.message // .' <<<"$body" 2>/dev/null || echo "$body")"
  fi
  printf '%s' "$body"
}

edit_id="$(api POST "$API/edits" | jq -r '.id')"
[ -n "$edit_id" ] && [ "$edit_id" != "null" ] || die "Play did not return an edit id"

track_json="$(api GET "$API/edits/$edit_id/tracks/$TRACK")"
status="$(jq -r --arg vc "$VERSION_CODE" \
  '[.releases[]? | select((.versionCodes // []) | index($vc)) | .status] | first // empty' <<<"$track_json")"

if [ -z "$status" ]; then
  held="$(jq -r '[.releases[]? | "\(.versionCodes // [] | join(",")) (\(.status))"] | join("; ")' <<<"$track_json")"
  die "versionCode $VERSION_CODE is not on the '$TRACK' track — the upload did not make it available. The track holds: ${held:-nothing}."
fi

echo "release_status=$status"
[ -n "${GITHUB_OUTPUT:-}" ] && echo "release_status=$status" >> "$GITHUB_OUTPUT"
[ -n "${GITHUB_STEP_SUMMARY:-}" ] && \
  echo "Play reports versionCode **$VERSION_CODE** on the **$TRACK** track with status \`$status\`." >> "$GITHUB_STEP_SUMMARY"

[ "$status" = "$EXPECTED_STATUS" ] \
  || die "versionCode $VERSION_CODE is on the '$TRACK' track as '$status', expected '$EXPECTED_STATUS' (a draft must be rolled out in the Play Console; a halted release was stopped by a human)."
echo "versionCode $VERSION_CODE is live on the '$TRACK' track ($status)."
