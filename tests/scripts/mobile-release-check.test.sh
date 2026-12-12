#!/usr/bin/env bash
#
# Tests for the release-channel checks run after a store upload (#345):
#   .github/scripts/play-track-check.sh — the uploaded versionCode really is on the Play track
#   .github/scripts/asc-build-check.sh  — App Store Connect processed the build and TestFlight can
#                                         hand it to testers (not just "altool said uploaded")
#
# Store-free: `curl` is a fake on PATH that answers by URL. The App Store Connect token is minted by
# the real script with the real openssl from a throwaway P-256 key, and this test verifies its ES256
# signature — so the JWT is proven, not mocked. Run locally with:
#   bash tests/scripts/mobile-release-check.test.sh
#
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
TRACK_CHECK="$ROOT/.github/scripts/play-track-check.sh"
ASC_CHECK="$ROOT/.github/scripts/asc-build-check.sh"

WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
STUBS="$WORK/stubs"; mkdir -p "$STUBS"

fail=0
check() { # check <description> <condition-result(0=pass)>
  if [ "$2" = "0" ]; then echo "  ✓ $1"; else echo "  ✗ $1"; fail=1; fi
}
run() { # run <script> <VAR=val ...>
  local script="$1"; shift
  : > "$WORK/github_output"; : > "$WORK/summary"; : > "$WORK/calls"; rm -f "$WORK/count" "$WORK/jwt"
  OUT="$(env PATH="$STUBS:$PATH" GITHUB_OUTPUT="$WORK/github_output" GITHUB_STEP_SUMMARY="$WORK/summary" \
    CALLS="$WORK/calls" STUB_DIR="$WORK" "$@" bash "$script" 2>&1)"; RC=$?
  GH_OUT="$(cat "$WORK/github_output")"
  SUMMARY="$(cat "$WORK/summary")"
}
has_output() { grep -qx "$1" <<<"$GH_OUT"; }

# ── stub: curl — Play Android Publisher + App Store Connect, answered by URL shape ───────────────
cat > "$STUBS/curl" <<'EOF'
#!/usr/bin/env bash
method=GET; url=""
while [ $# -gt 0 ]; do
  case "$1" in
    -X) method="$2"; shift 2 ;;
    -H) case "$2" in @*) grep -o 'Bearer .*' "${2#@}" | cut -d' ' -f2 > "$STUB_DIR/jwt" ;; esac; shift 2 ;;
    -o|-w|--max-time|--retry) shift 2 ;;
    http*) url="$1"; shift ;;
    *) shift ;;
  esac
done
echo "$method $url" >> "$CALLS"
fail() { echo "{\"error\":{\"message\":\"$1\"},\"errors\":[{\"detail\":\"$1\"}]}"; exit 22; }
case "$method $url" in
  # ── Google Play ──
  "POST "*"/applications/"*"/edits")   [ -n "${STUB_PLAY_FAIL:-}" ] && fail "$STUB_PLAY_FAIL"; echo '{"id":"edit-7"}' ;;
  "GET "*"/edits/edit-7/tracks/"*)     echo "${STUB_TRACK}" ;;
  "DELETE "*"/edits/edit-7")           echo '' ;;
  # ── App Store Connect ──
  "GET "*"/v1/apps?"*)                 apps='{"data":[{"id":"app-1","type":"apps"}]}'; echo "${STUB_APPS:-$apps}" ;;
  "GET "*"/v1/builds?"*)
    n=$(( $(cat "$STUB_DIR/count" 2>/dev/null || echo 0) + 1 )); echo "$n" > "$STUB_DIR/count"
    IFS=, read -ra states <<<"$STUB_STATES"
    i=$(( n - 1 )); [ "$i" -ge "${#states[@]}" ] && i=$(( ${#states[@]} - 1 ))
    s="${states[$i]}"
    if [ "$s" = "none" ]; then echo '{"data":[]}'
    else echo "{\"data\":[{\"id\":\"build-9\",\"type\":\"builds\",\"attributes\":{\"version\":\"42\",\"processingState\":\"$s\",\"expired\":false}}]}"; fi ;;
  "GET "*"/v1/builds/build-9/buildBetaDetail") echo "{\"data\":{\"attributes\":{\"internalBuildState\":\"${STUB_BETA:-READY_FOR_BETA_TESTING}\"}}}" ;;
  *) echo "unexpected curl call: $method $url" >&2; exit 2 ;;
esac
EOF
chmod +x "$STUBS/curl"

PLAY_ENV=(ACCESS_TOKEN=ya29.fake PACKAGE_NAME=com.davidacm.hotdice VERSION_CODE=42)
track() { # track <json releases array>
  echo "{\"track\":\"internal\",\"releases\":$1}"
}

echo "Track 1: the uploaded versionCode is live (completed) on the internal track → pass"
run "$TRACK_CHECK" "${PLAY_ENV[@]}" STUB_TRACK="$(track '[{"name":"1.0.20261212.42","versionCodes":["42"],"status":"completed"}]')"
check "exits 0" "$RC"
grep -q "^GET .*/applications/com.davidacm.hotdice/edits/edit-7/tracks/internal$" "$WORK/calls"; check "reads the internal track inside an edit" "$?"
grep -q "^DELETE .*/edits/edit-7$" "$WORK/calls"; check "discards the read-only edit" "$?"
! grep -q ":commit" "$WORK/calls"; check "never commits anything" "$?"
has_output "release_status=completed"; check "outputs the release status" "$?"
grep -q "42" <<<"$SUMMARY" && grep -q "internal" <<<"$SUMMARY"; check "reports the versionCode + track in the summary" "$?"

echo "Track 2: the versionCode is missing from the track (upload != available) → fail, naming what is there"
run "$TRACK_CHECK" "${PLAY_ENV[@]}" STUB_TRACK="$(track '[{"versionCodes":["41"],"status":"completed"}]')"
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"
grep -q "::error.*42.*not on the 'internal' track" <<<"$OUT"; check "says the versionCode is not on the track" "$?"
grep -q "41" <<<"$OUT"; check "lists what the track does hold" "$?"
grep -q "^DELETE .*/edits/edit-7$" "$WORK/calls"; check "still discards the edit" "$?"

echo "Track 3: a draft release passes only when a draft was expected (PLAY_RELEASE_STATUS=draft)"
DRAFT="$(track '[{"versionCodes":["42"],"status":"draft"}]')"
run "$TRACK_CHECK" "${PLAY_ENV[@]}" STUB_TRACK="$DRAFT"
[ "$RC" -ne 0 ]; check "an unexpected draft fails" "$?"
grep -q "draft" <<<"$OUT"; check "says it is a draft" "$?"
run "$TRACK_CHECK" "${PLAY_ENV[@]}" EXPECTED_STATUS=draft STUB_TRACK="$DRAFT"
check "an expected draft passes" "$RC"

echo "Track 4: a halted release fails"
run "$TRACK_CHECK" "${PLAY_ENV[@]}" STUB_TRACK="$(track '[{"versionCodes":["42"],"status":"halted"}]')"
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"

echo "Track 5: bad input is rejected before any API call; the token is never printed"
run "$TRACK_CHECK" ACCESS_TOKEN=ya29.fake PACKAGE_NAME=com.davidacm.hotdice VERSION_CODE=abc STUB_TRACK='{}'
[ "$RC" -ne 0 ]; check "a non-numeric versionCode exits non-zero" "$?"
[ ! -s "$WORK/calls" ]; check "no API call made" "$?"
run "$TRACK_CHECK" "${PLAY_ENV[@]}" STUB_TRACK="$(track '[{"versionCodes":["42"],"status":"completed"}]')"
! grep -q "ya29.fake" <<<"$OUT"; check "token not echoed" "$?"

echo "Track 6: Play refusing the read fails with its message"
run "$TRACK_CHECK" "${PLAY_ENV[@]}" STUB_PLAY_FAIL="The caller does not have permission" STUB_TRACK='{}'
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"
grep -q "does not have permission" <<<"$OUT"; check "prints Play's message" "$?"

# ── App Store Connect ───────────────────────────────────────────────────────────────────────────
openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out "$WORK/AuthKey.p8" 2>/dev/null
openssl pkey -in "$WORK/AuthKey.p8" -pubout -out "$WORK/pub.pem" 2>/dev/null
ASC_ENV=(HOME="$WORK/home" ASC_KEY_ID=ABC123DEFG ASC_ISSUER_ID=69a6de70-0000-47e3-e053-5b8c7c11a4d1
         ASC_API_KEY_P8="$(cat "$WORK/AuthKey.p8")" BUNDLE_ID=com.davidacm.hotdice BUILD_NUMBER=42
         POLL_SECONDS=0 WAIT_SECONDS=60)

# verify_jwt <token> — the ES256 signature verifies against the key's public half, and the claims
# are the ones App Store Connect requires.
verify_jwt() {
  python3 - "$1" "$WORK" <<'PY'
import base64, json, subprocess, sys
token, work = sys.argv[1], sys.argv[2]
h, p, s = token.split(".")
d = lambda x: base64.urlsafe_b64decode(x + "=" * (-len(x) % 4))
header, claims, sig = json.loads(d(h)), json.loads(d(p)), d(s)
assert header == {"alg": "ES256", "kid": "ABC123DEFG", "typ": "JWT"}, header
assert claims["iss"] == "69a6de70-0000-47e3-e053-5b8c7c11a4d1", claims
assert claims["aud"] == "appstoreconnect-v1", claims
assert 0 < claims["exp"] - claims["iat"] <= 1200, claims   # Apple rejects tokens over 20 minutes
assert len(sig) == 64, len(sig)                             # raw r||s, not DER
def der_int(b):
    b = b.lstrip(b"\0") or b"\0"
    if b[0] & 0x80: b = b"\0" + b
    return b"\x02" + bytes([len(b)]) + b
body = der_int(sig[:32]) + der_int(sig[32:])
open(f"{work}/sig.der", "wb").write(b"\x30" + bytes([len(body)]) + body)
open(f"{work}/signed.txt", "wb").write(f"{h}.{p}".encode())
r = subprocess.run(["openssl", "dgst", "-sha256", "-verify", f"{work}/pub.pem",
                    "-signature", f"{work}/sig.der", f"{work}/signed.txt"], capture_output=True)
sys.exit(r.returncode)
PY
}

echo "ASC 1: a build that is still processing, then valid and ready for testers → pass"
run "$ASC_CHECK" "${ASC_ENV[@]}" STUB_STATES=none,PROCESSING,VALID
check "exits 0" "$RC"
grep -q "^GET .*/v1/apps?filter\[bundleId\]=com.davidacm.hotdice" "$WORK/calls"; check "looks the app up by bundle id" "$?"
grep -q "^GET .*/v1/builds?filter\[app\]=app-1&filter\[version\]=42" "$WORK/calls"; check "looks the build up by app + build number" "$?"
[ "$(cat "$WORK/count")" = "3" ]; check "polls until the build is VALID" "$?"
grep -q "^GET .*/v1/builds/build-9/buildBetaDetail$" "$WORK/calls"; check "checks TestFlight's view of the build" "$?"
has_output "processing_state=VALID"; check "outputs the processing state" "$?"
has_output "beta_state=READY_FOR_BETA_TESTING"; check "outputs the TestFlight state" "$?"
verify_jwt "$(cat "$WORK/jwt")"; check "the bearer token is an ES256 JWT that verifies with the API key" "$?"
[ ! -e "$WORK/home/.appstoreconnect/private_keys/AuthKey_ABC123DEFG.p8" ] && [ -z "$(find "$WORK/home" -name '*.p8' 2>/dev/null)" ]
check "leaves no key file behind" "$?"
! grep -q "BEGIN PRIVATE KEY" <<<"$OUT"; check "never prints the key" "$?"

echo "ASC 2: Apple rejected the build in processing → fail with the state"
run "$ASC_CHECK" "${ASC_ENV[@]}" STUB_STATES=PROCESSING,INVALID
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"
grep -q "::error.*INVALID" <<<"$OUT"; check "names the state" "$?"

echo "ASC 3: still processing when the wait runs out → fail, saying it may still land"
run "$ASC_CHECK" "${ASC_ENV[@]}" STUB_STATES=PROCESSING WAIT_SECONDS=0
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"
grep -q "::error.*still PROCESSING" <<<"$OUT"; check "says it is still processing" "$?"

echo "ASC 4: processed but held for export compliance → fail with the fix"
run "$ASC_CHECK" "${ASC_ENV[@]}" STUB_STATES=VALID STUB_BETA=MISSING_EXPORT_COMPLIANCE
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"
grep -q "ITSAppUsesNonExemptEncryption" <<<"$OUT"; check "points at the Info.plist answer" "$?"

echo "ASC 5: the app is not in App Store Connect → fail before polling"
run "$ASC_CHECK" "${ASC_ENV[@]}" STUB_STATES=VALID STUB_APPS='{"data":[]}'
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"
grep -q "com.davidacm.hotdice" <<<"$OUT"; check "names the bundle id" "$?"
! grep -q "/v1/builds" "$WORK/calls"; check "never polls builds" "$?"

echo "ASC 6: missing secret / malformed inputs fail before any API call"
run "$ASC_CHECK" "${ASC_ENV[@]}" ASC_API_KEY_P8= STUB_STATES=VALID
[ "$RC" -ne 0 ]; check "no key exits non-zero" "$?"
grep -q "ASC_API_KEY_P8" <<<"$OUT"; check "names the missing secret" "$?"
run "$ASC_CHECK" "${ASC_ENV[@]}" BUILD_NUMBER='42&x=1' STUB_STATES=VALID
[ "$RC" -ne 0 ]; check "a non-numeric build number exits non-zero" "$?"
[ ! -s "$WORK/calls" ]; check "no API call made" "$?"

echo ""
if [ "$fail" = "0" ]; then echo "All release-check tests passed."; else echo "FAILURES above."; fi
exit "$fail"
