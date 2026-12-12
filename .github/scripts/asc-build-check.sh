#!/usr/bin/env bash
#
# Release-channel check (#345): after testflight-upload.sh, wait until App Store Connect has
# processed the build and TestFlight can hand it to testers — `altool` succeeding only means Apple
# received the file. Uses the App Store Connect REST API with a short-lived ES256 JWT minted from the
# same API key as the upload (openssl + python3 only, both on every macOS and Linux runner).
#
# Inputs (env):
#   ASC_KEY_ID, ASC_ISSUER_ID, ASC_API_KEY_P8   the App Store Connect API key (as for the upload)
#   BUNDLE_ID      required — com.davidacm.hotdice
#   BUILD_NUMBER   required — CFBundleVersion of the upload (the build's version_code)
#   WAIT_SECONDS   optional — how long to wait for processing (default 1800)
#   POLL_SECONDS   optional — default 60
#
# Outputs (stdout + $GITHUB_OUTPUT): processing_state, beta_state. A line in $GITHUB_STEP_SUMMARY.
# The key is written owner-only to a temp file and deleted on exit. Tested with a stubbed curl and a
# real throwaway key (the JWT signature is verified) in tests/scripts/mobile-release-check.test.sh.
#
set -euo pipefail

die() { echo "::error title=TestFlight check::$*" >&2; exit 1; }

ASC_KEY_ID="${ASC_KEY_ID:-}"
ASC_ISSUER_ID="${ASC_ISSUER_ID:-}"
ASC_API_KEY_P8="${ASC_API_KEY_P8:-}"
BUNDLE_ID="${BUNDLE_ID:-}"
BUILD_NUMBER="${BUILD_NUMBER:-}"
WAIT_SECONDS="${WAIT_SECONDS:-1800}"
POLL_SECONDS="${POLL_SECONDS:-60}"

[ -n "$ASC_API_KEY_P8" ] || die "ASC_API_KEY_P8 is empty — add it as a secret of the 'testflight' environment (docs/mobile-store-release.md)"
[[ "$ASC_KEY_ID" =~ ^[A-Za-z0-9]+$ ]] || die "ASC_KEY_ID must be alphanumeric"
[[ "$ASC_ISSUER_ID" =~ ^[A-Za-z0-9-]+$ ]] || die "ASC_ISSUER_ID must be a UUID"
[[ "$BUNDLE_ID" =~ ^[A-Za-z0-9.-]+$ ]] || die "invalid BUNDLE_ID '$BUNDLE_ID'"
[[ "$BUILD_NUMBER" =~ ^[0-9]+$ ]] || die "BUILD_NUMBER must be numeric, got '$BUILD_NUMBER'"
[[ "$WAIT_SECONDS" =~ ^[0-9]+$ && "$POLL_SECONDS" =~ ^[0-9]+$ ]] || die "WAIT_SECONDS/POLL_SECONDS must be whole seconds"

readonly API="https://api.appstoreconnect.apple.com/v1"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
( umask 077 && printf '%s\n' "$ASC_API_KEY_P8" > "$work/key.p8" )

b64url() { openssl base64 -A | tr '+/' '-_' | tr -d '='; }

# A fresh token per request: Apple caps a token's life at 20 minutes and the wait can be longer.
jwt() {
  local now header claims sig
  now="$(date -u +%s)"
  header="$(printf '{"alg":"ES256","kid":"%s","typ":"JWT"}' "$ASC_KEY_ID" | b64url)"
  claims="$(printf '{"iss":"%s","iat":%d,"exp":%d,"aud":"appstoreconnect-v1"}' "$ASC_ISSUER_ID" "$now" "$((now + 1200))" | b64url)"
  # openssl emits an ASN.1 DER signature; JWS ES256 wants the raw 64-byte r||s.
  sig="$(printf '%s.%s' "$header" "$claims" | openssl dgst -sha256 -sign "$work/key.p8" -binary \
    | python3 -c '
import sys
d = sys.stdin.buffer.read()
i = 2 if d[1] < 0x80 else 2 + (d[1] & 0x7f)
out = b""
for _ in range(2):
    assert d[i] == 2; n = d[i + 1]; v = d[i + 2:i + 2 + n]; i += 2 + n
    out += v.lstrip(b"\0").rjust(32, b"\0")
sys.stdout.buffer.write(out)' | b64url)" || die "could not sign the App Store Connect token (is ASC_API_KEY_P8 a valid .p8?)"
  printf '%s.%s.%s' "$header" "$claims" "$sig"
}

api() { # api <URL> — GET with a fresh token; prints the body, or fails with Apple's message
  local body
  printf 'Authorization: Bearer %s\n' "$(jwt)" > "$work/auth"
  if ! body="$(curl -sS -g --fail-with-body -H "@$work/auth" "$1")"; then
    die "GET ${1#"$API"} failed: $(jq -r '.errors[0].detail // .' <<<"$body" 2>/dev/null || echo "$body")"
  fi
  printf '%s' "$body"
}

emit() {
  echo "$1=$2"
  [ -n "${GITHUB_OUTPUT:-}" ] && echo "$1=$2" >> "$GITHUB_OUTPUT"
  return 0
}

app_id="$(api "$API/apps?filter[bundleId]=$BUNDLE_ID&fields[apps]=bundleId&limit=1" | jq -r '.data[0].id // empty')"
[ -n "$app_id" ] || die "App Store Connect has no app with bundle id $BUNDLE_ID (or the API key cannot see it)"

deadline=$(( $(date -u +%s) + WAIT_SECONDS ))
state="NOT_LISTED"
while :; do
  build="$(api "$API/builds?filter[app]=$app_id&filter[version]=$BUILD_NUMBER&fields[builds]=version,processingState,expired&limit=1")"
  build_id="$(jq -r '.data[0].id // empty' <<<"$build")"
  [ -n "$build_id" ] && state="$(jq -r '.data[0].attributes.processingState' <<<"$build")"
  case "$state" in
    VALID) break ;;
    FAILED|INVALID) die "App Store Connect build $BUILD_NUMBER processing ended $state — check the email from Apple / the build in App Store Connect" ;;
  esac
  if [ "$(date -u +%s)" -ge "$deadline" ]; then
    die "build $BUILD_NUMBER is still $state after ${WAIT_SECONDS}s. It may still land: check TestFlight in App Store Connect before re-running"
  fi
  echo "Build $BUILD_NUMBER: $state — waiting ${POLL_SECONDS}s…"
  sleep "$POLL_SECONDS"
done

beta="$(api "$API/builds/$build_id/buildBetaDetail" | jq -r '.data.attributes.internalBuildState // empty')"
emit processing_state "$state"
emit beta_state "$beta"
[ -n "${GITHUB_STEP_SUMMARY:-}" ] && \
  echo "App Store Connect reports build **$BUILD_NUMBER** as \`$state\`, TestFlight state \`${beta:-unknown}\`." >> "$GITHUB_STEP_SUMMARY"

case "$beta" in
  READY_FOR_BETA_TESTING|IN_BETA_TESTING) echo "Build $BUILD_NUMBER is processed and available to TestFlight testers." ;;
  MISSING_EXPORT_COMPLIANCE) die "build $BUILD_NUMBER is held for export compliance — the shell's Info.plist must declare ITSAppUsesNonExemptEncryption=false (or answer it in App Store Connect)" ;;
  *) die "build $BUILD_NUMBER is processed but TestFlight reports '$beta', not ready for testers" ;;
esac
