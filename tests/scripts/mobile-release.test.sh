#!/usr/bin/env bash
#
# Tests for the mobile store-release scripts (#340):
#   .github/scripts/mobile-release-resolve.sh  — which build run to release, and its artifact names
#   .github/scripts/mobile-release-plan.sh     — per store: release, skip (with a notice), or fail
#   .github/scripts/play-upload.sh             — the Google Play edits-API sequence
#   .github/scripts/testflight-upload.sh       — the altool upload with an App Store Connect API key
#
# Everything a store would see is stubbed: `gh`, `curl` and `xcrun` are fakes on PATH that record
# their arguments and answer with canned responses. The Android signature check uses the real JDK
# keytool/jarsigner on throwaway bundles, so "debug-signed" and "unsigned" are proven, not mocked.
# Run locally with:  bash tests/scripts/mobile-release.test.sh
#
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
RESOLVE="$ROOT/.github/scripts/mobile-release-resolve.sh"
PLAN="$ROOT/.github/scripts/mobile-release-plan.sh"
PLAY="$ROOT/.github/scripts/play-upload.sh"
TESTFLIGHT="$ROOT/.github/scripts/testflight-upload.sh"

WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
STUBS="$WORK/stubs"; mkdir -p "$STUBS"

fail=0
check() { # check <description> <condition-result(0=pass)>
  if [ "$2" = "0" ]; then echo "  ✓ $1"; else echo "  ✗ $1"; fail=1; fi
}

# run <script> <VAR=val ...> — run with the stubs first on PATH; stdout+stderr in $OUT, rc in $RC,
# and $GITHUB_OUTPUT captured in $GH_OUT.
run() {
  local script="$1"; shift
  : > "$WORK/github_output"; : > "$WORK/summary"; : > "$WORK/calls"
  OUT="$(env PATH="$STUBS:$PATH" GITHUB_OUTPUT="$WORK/github_output" GITHUB_STEP_SUMMARY="$WORK/summary" \
    CALLS="$WORK/calls" STUB_DIR="$WORK" "$@" bash "$script" 2>&1)"; RC=$?
  GH_OUT="$(cat "$WORK/github_output")"
}
has_output() { grep -qx "$1" <<<"$GH_OUT"; }

# ── stub: gh ────────────────────────────────────────────────────────────────────────────────────
# Answers `gh api <path> [--jq ...]` from files in $STUB_DIR/gh/<sanitised path>.json; --jq is applied
# with the real jq so the script's queries are exercised for real.
cat > "$STUBS/gh" <<'EOF'
#!/usr/bin/env bash
echo "gh $*" >> "$CALLS"
[ "$1" = "api" ] || exit 2
path="$2"; shift 2
jq_expr=""
while [ $# -gt 0 ]; do
  case "$1" in --jq) jq_expr="$2"; shift 2 ;; *) shift ;; esac
done
key="$(echo "$path" | sed 's/[^A-Za-z0-9]/_/g')"
file="$STUB_DIR/gh/$key.json"
[ -f "$file" ] || { echo "gh: 404 Not Found ($path)" >&2; exit 1; }
if [ -n "$jq_expr" ]; then jq -r "$jq_expr" "$file"; else cat "$file"; fi
EOF
chmod +x "$STUBS/gh"
gh_answer() { # gh_answer <api path> <json>
  mkdir -p "$WORK/gh"
  echo "$2" > "$WORK/gh/$(echo "$1" | sed 's/[^A-Za-z0-9]/_/g').json"
}

REPO="david-acm/farkle"
good_run() { # good_run <id> — a successful push build of mobile-build.yml on main, with both artifacts
  gh_answer "repos/$REPO/actions/runs/$1" \
    "{\"id\":$1,\"path\":\".github/workflows/mobile-build.yml\",\"conclusion\":\"success\",\"head_branch\":\"main\",\"event\":\"push\",\"head_sha\":\"abc123\"}"
  gh_answer "repos/$REPO/actions/runs/$1/artifacts?per_page=100" \
    '{"artifacts":[{"name":"hotdice-android-1.0.20261212.42","expired":false},{"name":"hotdice-ios-1.0.20261212.42","expired":false}]}'
}

echo "Resolve 1: an explicit run id of a green main build resolves to its artifacts"
good_run 1001
run "$RESOLVE" REPO="$REPO" RUN_ID=1001
check "exits 0" "$RC"
has_output "run_id=1001"; check "outputs the run id" "$?"
has_output "android_artifact=hotdice-android-1.0.20261212.42"; check "outputs the Android artifact name" "$?"
has_output "ios_artifact=hotdice-ios-1.0.20261212.42"; check "outputs the iOS artifact name" "$?"
has_output "build_version=1.0.20261212.42"; check "outputs the build version from the artifact name" "$?"
has_output "head_sha=abc123"; check "outputs the commit the build was cut from" "$?"

echo "Resolve 2: no run id → the latest successful main build of mobile-build.yml"
good_run 1002
gh_answer "repos/$REPO/actions/workflows/mobile-build.yml/runs?branch=main&status=success&per_page=1" \
  '{"workflow_runs":[{"id":1002}]}'
run "$RESOLVE" REPO="$REPO" RUN_ID=
check "exits 0" "$RC"
has_output "run_id=1002"; check "picks the latest green main run" "$?"

echo "Resolve 3: a build from another branch is refused (dispatchable builds run on any branch)"
gh_answer "repos/$REPO/actions/runs/1003" \
  '{"id":1003,"path":".github/workflows/mobile-build.yml","conclusion":"success","head_branch":"my-feature","event":"workflow_dispatch","head_sha":"def"}'
run "$RESOLVE" REPO="$REPO" RUN_ID=1003
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"
grep -q "main" <<<"$OUT"; check "says why (not main)" "$?"

echo "Resolve 4: a run of a different workflow is refused"
gh_answer "repos/$REPO/actions/runs/1004" \
  '{"id":1004,"path":".github/workflows/storyboard.yml","conclusion":"success","head_branch":"main","event":"push","head_sha":"x"}'
run "$RESOLVE" REPO="$REPO" RUN_ID=1004
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"

echo "Resolve 5: a failed build is refused"
gh_answer "repos/$REPO/actions/runs/1005" \
  '{"id":1005,"path":".github/workflows/mobile-build.yml","conclusion":"failure","head_branch":"main","event":"push","head_sha":"x"}'
run "$RESOLVE" REPO="$REPO" RUN_ID=1005
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"

echo "Resolve 6: an unsigned iOS build (no .ipa artifact) and an expired Android artifact resolve to empty names"
gh_answer "repos/$REPO/actions/runs/1006" \
  '{"id":1006,"path":".github/workflows/mobile-build.yml","conclusion":"success","head_branch":"main","event":"push","head_sha":"x"}'
gh_answer "repos/$REPO/actions/runs/1006/artifacts?per_page=100" \
  '{"artifacts":[{"name":"hotdice-android-1.0.20261101.7","expired":true}]}'
run "$RESOLVE" REPO="$REPO" RUN_ID=1006
check "exits 0 (missing artifacts are the plan's call, not an error)" "$RC"
has_output "android_artifact="; check "expired Android artifact → empty name" "$?"
has_output "ios_artifact="; check "absent iOS artifact → empty name" "$?"

echo "Resolve 7: a non-numeric run id is rejected before any API call"
run "$RESOLVE" REPO="$REPO" RUN_ID='1;rm -rf /'
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"
[ ! -s "$WORK/calls" ]; check "makes no gh call" "$?"

# ── throwaway Android bundles: release-signed, debug-signed, unsigned ───────────────────────────
make_bundle() { # make_bundle <path> — a minimal zip standing in for an .aab
  local dir; dir="$(mktemp -d)"
  mkdir -p "$dir/base/manifest"; echo "<manifest/>" > "$dir/base/manifest/AndroidManifest.xml"
  (cd "$dir" && zip -qr "$1" base); rm -rf "$dir"
}
sign_bundle() { # sign_bundle <path> <dname>
  local ks="$WORK/ks-$RANDOM.jks"
  keytool -genkeypair -keystore "$ks" -storepass changeit -keypass changeit -alias k \
    -keyalg RSA -keysize 2048 -validity 2 -dname "$2" >/dev/null 2>&1
  jarsigner -keystore "$ks" -storepass changeit -keypass changeit "$1" k >/dev/null 2>&1
}
mkdir -p "$WORK/aab/signed" "$WORK/aab/debug" "$WORK/aab/unsigned"
make_bundle "$WORK/aab/signed/com.davidacm.hotdice-Signed.aab";  sign_bundle "$WORK/aab/signed/com.davidacm.hotdice-Signed.aab" "CN=HotDice Upload"
make_bundle "$WORK/aab/debug/com.davidacm.hotdice-Signed.aab";   sign_bundle "$WORK/aab/debug/com.davidacm.hotdice-Signed.aab" "CN=Android Debug,O=Android,C=US"
make_bundle "$WORK/aab/unsigned/com.davidacm.hotdice.aab"

gated_env() { # gated_env <name> <reviewer-rule-count>
  local rules='[]'
  [ "$2" -gt 0 ] && rules='[{"type":"required_reviewers","reviewers":[{"type":"User"}]},{"type":"branch_policy"}]'
  [ "$2" -eq 0 ] && rules='[{"type":"branch_policy"}]'
  gh_answer "repos/$REPO/environments/$1" "{\"name\":\"$1\",\"protection_rules\":$rules}"
}
gated_env testflight 1
gated_env google-play-internal 1

ASC_ON=(ASC_KEY_ID=ABC123DEFG ASC_ISSUER_ID=69a6de70-0000-47e3-e053-5b8c7c11a4d1)
PLAY_ON=(PLAY_WORKLOAD_IDENTITY_PROVIDER=projects/1/locations/global/workloadIdentityPools/gh/providers/gh
         PLAY_SERVICE_ACCOUNT_EMAIL=play-publisher@hotdice.iam.gserviceaccount.com)
ARTS=(REPO="$REPO" IOS_ARTIFACT=hotdice-ios-1.0.20261212.42 ANDROID_ARTIFACT=hotdice-android-1.0.20261212.42)

echo "Plan 1: nothing configured → both stores skip cleanly with a notice, and nothing fails"
run "$PLAN" "${ARTS[@]}" AAB_DIR="$WORK/aab/signed"
check "exits 0" "$RC"
has_output "ios_ready=false"; check "iOS not ready" "$?"
has_output "android_ready=false"; check "Android not ready" "$?"
[ "$(grep -c '::notice' <<<"$OUT")" -ge 2 ]; check "one ::notice per skipped store" "$?"
grep -q "ASC_KEY_ID" <<<"$OUT"; check "the iOS notice names the variable to set" "$?"
grep -q "PLAY_WORKLOAD_IDENTITY_PROVIDER" <<<"$OUT"; check "the Android notice names the variable to set" "$?"
grep -q "TestFlight" "$WORK/summary"; check "writes a job summary" "$?"

echo "Plan 2: everything configured, signed artifacts → both stores ready"
run "$PLAN" "${ASC_ON[@]}" "${PLAY_ON[@]}" "${ARTS[@]}" AAB_DIR="$WORK/aab/signed"
check "exits 0" "$RC"
has_output "ios_ready=true"; check "iOS ready" "$?"
has_output "android_ready=true"; check "Android ready" "$?"

echo "Plan 3: half-configured credentials are a misconfiguration → fail loudly"
run "$PLAN" ASC_KEY_ID=ABC123DEFG "${ARTS[@]}" AAB_DIR="$WORK/aab/signed"
[ "$RC" -ne 0 ]; check "ASC_KEY_ID without ASC_ISSUER_ID exits non-zero" "$?"
grep -q "ASC_ISSUER_ID" <<<"$OUT"; check "names the missing variable" "$?"
run "$PLAN" PLAY_SERVICE_ACCOUNT_EMAIL=sa@x.iam.gserviceaccount.com "${ARTS[@]}" AAB_DIR="$WORK/aab/signed"
[ "$RC" -ne 0 ]; check "a Play service account without the provider exits non-zero" "$?"

echo "Plan 4: configured but the build was unsigned → skip with a notice (store would reject it)"
run "$PLAN" "${ASC_ON[@]}" "${PLAY_ON[@]}" REPO="$REPO" IOS_ARTIFACT= ANDROID_ARTIFACT=hotdice-android-1.0.20261212.42 AAB_DIR="$WORK/aab/unsigned"
check "exits 0" "$RC"
has_output "ios_ready=false"; check "no .ipa artifact → iOS not ready" "$?"
has_output "android_ready=false"; check "unsigned .aab → Android not ready" "$?"
grep -qi "unsigned" <<<"$OUT"; check "says the bundle is unsigned" "$?"

echo "Plan 5: a debug-signed .aab is refused (Play rejects debug certificates)"
run "$PLAN" "${PLAY_ON[@]}" "${ARTS[@]}" AAB_DIR="$WORK/aab/debug"
check "exits 0" "$RC"
has_output "android_ready=false"; check "Android not ready" "$?"
grep -qi "debug" <<<"$OUT"; check "says it is debug-signed" "$?"

echo "Plan 6: the stores input limits the release to one platform"
run "$PLAN" "${ASC_ON[@]}" "${PLAY_ON[@]}" "${ARTS[@]}" AAB_DIR="$WORK/aab/signed" STORES=ios
has_output "ios_ready=true"; check "iOS still ready" "$?"
has_output "android_ready=false"; check "Android deselected" "$?"
run "$PLAN" "${ASC_ON[@]}" "${PLAY_ON[@]}" "${ARTS[@]}" AAB_DIR="$WORK/aab/signed" STORES=bogus
[ "$RC" -ne 0 ]; check "an unknown stores value exits non-zero" "$?"

echo "Plan 7: the signed .aab path is handed to the upload job"
run "$PLAN" "${PLAY_ON[@]}" "${ARTS[@]}" AAB_DIR="$WORK/aab/signed"
has_output "android_aab=com.davidacm.hotdice-Signed.aab"; check "outputs the bundle file name" "$?"

echo "Plan 8: fail closed when a store's environment is not gated by a required reviewer"
gated_env testflight 0
rm -f "$WORK/gh/$(echo "repos/$REPO/environments/google-play-internal" | sed 's/[^A-Za-z0-9]/_/g').json"
run "$PLAN" "${ASC_ON[@]}" "${PLAY_ON[@]}" "${ARTS[@]}" AAB_DIR="$WORK/aab/signed"
check "exits 0 (a skip, not a red build)" "$RC"
has_output "ios_ready=false"; check "testflight without required reviewers → not ready" "$?"
has_output "android_ready=false"; check "a missing google-play-internal environment → not ready" "$?"
grep -q "::warning.*testflight.*required reviewer" <<<"$OUT"; check "warns that testflight is ungated" "$?"
grep -q "google-play-internal" <<<"$OUT"; check "names the missing environment" "$?"
gated_env testflight 1
gated_env google-play-internal 1

# ── stub: curl (Google Play Android Publisher API) ──────────────────────────────────────────────
# Logs "METHOD URL" per call and answers by URL shape. STUB_FAIL_ON=<substring> makes the matching
# call fail the way curl --fail-with-body does (exit 22, error body on stdout).
cat > "$STUBS/curl" <<'EOF'
#!/usr/bin/env bash
method=GET; url=""; data=""
while [ $# -gt 0 ]; do
  case "$1" in
    -X) method="$2"; shift 2 ;;
    --data|--data-binary|-d) data="$2"; [ "$method" = GET ] && method=POST; shift 2 ;;
    -H|-o|-w|--retry|--retry-delay|--max-time) shift 2 ;;
    http*) url="$1"; shift ;;
    *) shift ;;
  esac
done
echo "$method $url" >> "$CALLS"
[ -n "$data" ] && [ "${data#@}" = "$data" ] && echo "BODY $data" >> "$CALLS"
if [ -n "${STUB_FAIL_ON:-}" ] && [[ "$url" == *"$STUB_FAIL_ON"* ]]; then
  echo "{\"error\":{\"code\":403,\"message\":\"${STUB_FAIL_MSG:-APK specifies a version code that has already been used.}\"}}"
  exit 22
fi
case "$method $url" in
  "POST "*"/edits")              echo '{"id":"edit-42","expiryTimeSeconds":"9999999999"}' ;;
  "POST "*"/bundles?uploadType=media") echo '{"versionCode":42,"sha256":"aa"}' ;;
  "PUT "*"/tracks/"*)            echo '{"track":"internal","releases":[]}' ;;
  "POST "*":commit")             echo '{"id":"edit-42"}' ;;
  "DELETE "*)                    echo '' ;;
  *) echo "unexpected curl call: $method $url" >&2; exit 2 ;;
esac
EOF
chmod +x "$STUBS/curl"

PLAY_ENV=(ACCESS_TOKEN=ya29.fake PACKAGE_NAME=com.davidacm.hotdice AAB="$WORK/aab/signed/com.davidacm.hotdice-Signed.aab"
          RELEASE_NAME=1.0.20261212.42)

echo "Play 1: the edits sequence — insert, upload bundle, set the internal track, commit"
run "$PLAY" "${PLAY_ENV[@]}"
check "exits 0" "$RC"
grep -n . "$WORK/calls" | grep -v BODY | sed 's/^[0-9]*://' > "$WORK/seq"
sed -n 1p "$WORK/seq" | grep -q "^POST .*/applications/com.davidacm.hotdice/edits$"; check "1st: insert an edit" "$?"
sed -n 2p "$WORK/seq" | grep -q "^POST .*/upload/androidpublisher/v3/applications/com.davidacm.hotdice/edits/edit-42/bundles?uploadType=media$"; check "2nd: upload the bundle into that edit" "$?"
sed -n 3p "$WORK/seq" | grep -q "^PUT .*/edits/edit-42/tracks/internal$"; check "3rd: update the internal track" "$?"
sed -n 4p "$WORK/seq" | grep -q "^POST .*/edits/edit-42:commit$"; check "4th: commit the edit" "$?"
body="$(sed -n 's/^BODY //p' "$WORK/calls" | head -1)"
[ "$(jq -r '.releases[0].versionCodes[0]' <<<"$body")" = "42" ]; check "the track release carries the uploaded versionCode" "$?"
[ "$(jq -r '.releases[0].status' <<<"$body")" = "completed" ]; check "default release status is completed" "$?"
[ "$(jq -r '.releases[0].name' <<<"$body")" = "1.0.20261212.42" ]; check "the release is named by the build version" "$?"
has_output "version_code=42"; check "outputs the versionCode Play accepted" "$?"

echo "Play 2: a draft status and another track are honoured"
run "$PLAY" "${PLAY_ENV[@]}" RELEASE_STATUS=draft TRACK=alpha
check "exits 0" "$RC"
grep -q "^PUT .*/tracks/alpha$" "$WORK/calls"; check "updates the named track" "$?"
body="$(sed -n 's/^BODY //p' "$WORK/calls" | head -1)"
[ "$(jq -r '.releases[0].status' <<<"$body")" = "draft" ]; check "status draft" "$?"

echo "Play 3: an invalid status or a missing bundle is rejected before any API call"
run "$PLAY" "${PLAY_ENV[@]}" RELEASE_STATUS=inProgress
[ "$RC" -ne 0 ]; check "inProgress (needs a userFraction) is refused" "$?"
[ ! -s "$WORK/calls" ]; check "no API call made" "$?"
run "$PLAY" ACCESS_TOKEN=ya29.fake PACKAGE_NAME=com.davidacm.hotdice AAB="$WORK/nope.aab"
[ "$RC" -ne 0 ]; check "a missing .aab exits non-zero" "$?"
[ ! -s "$WORK/calls" ]; check "no API call made" "$?"

echo "Play 4: a rejected upload fails, surfaces Play's message, and abandons the edit"
run "$PLAY" "${PLAY_ENV[@]}" STUB_FAIL_ON=/bundles
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"
grep -q "already been used" <<<"$OUT"; check "prints Play's error message" "$?"
grep -q "^DELETE .*/edits/edit-42$" "$WORK/calls"; check "deletes the open edit" "$?"
! grep -q ":commit" "$WORK/calls"; check "never commits" "$?"

echo "Play 6: the app's first bundle (which the API cannot create) fails with the manual step spelled out"
run "$PLAY" "${PLAY_ENV[@]}" STUB_FAIL_ON=/applications/com.davidacm.hotdice/edits STUB_FAIL_MSG="Package not found: com.davidacm.hotdice."
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"
grep -qi "first" <<<"$OUT" && grep -q "Play Console" <<<"$OUT"; check "says the first bundle must be uploaded in the Play Console" "$?"
grep -q "mobile-store-release.md" <<<"$OUT"; check "points at the runbook" "$?"

echo "Play 7: a draft app tells you to set PLAY_RELEASE_STATUS=draft"
run "$PLAY" "${PLAY_ENV[@]}" STUB_FAIL_ON=/tracks/ STUB_FAIL_MSG="Only releases with status draft may be created on draft app."
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"
grep -q "PLAY_RELEASE_STATUS=draft" <<<"$OUT"; check "names the variable to set" "$?"
grep -q "^DELETE .*/edits/edit-42$" "$WORK/calls"; check "abandons the edit" "$?"

echo "Play 5: the access token never appears in the output"
run "$PLAY" "${PLAY_ENV[@]}"
! grep -q "ya29.fake" <<<"$OUT"; check "token not echoed" "$?"

# ── stub: xcrun (altool) ────────────────────────────────────────────────────────────────────────
# Records its arguments and whether the API key file was in place (and private) at upload time.
cat > "$STUBS/xcrun" <<'EOF'
#!/usr/bin/env bash
echo "xcrun $*" >> "$CALLS"
key_id=""; prev=""
for a in "$@"; do [ "$prev" = "--apiKey" ] && key_id="$a"; prev="$a"; done
f="$HOME/.appstoreconnect/private_keys/AuthKey_${key_id}.p8"
if [ -f "$f" ]; then echo "KEYFILE present mode=$(stat -c %a "$f" 2>/dev/null || stat -f %Lp "$f") content=$(cat "$f")" >> "$CALLS"; fi
[ -n "${STUB_ALTOOL_FAIL:-}" ] && { echo '{"product-errors":[{"message":"The bundle version must be higher."}]}'; exit 1; }
echo '{"success-message":"No errors uploading"}'
EOF
chmod +x "$STUBS/xcrun"
touch "$WORK/HotDice.ipa"
TF_ENV=(HOME="$WORK/home" ASC_KEY_ID=ABC123DEFG ASC_ISSUER_ID=69a6de70-0000-47e3-e053-5b8c7c11a4d1
        ASC_API_KEY_P8="-----BEGIN PRIVATE KEY-----FAKE-----END PRIVATE KEY-----" IPA="$WORK/HotDice.ipa")

echo "TestFlight 1: uploads the .ipa with the API key, then removes the key"
run "$TESTFLIGHT" "${TF_ENV[@]}"
check "exits 0" "$RC"
grep -q -- "altool --upload-app -f $WORK/HotDice.ipa -t ios --apiKey ABC123DEFG --apiIssuer 69a6de70-0000-47e3-e053-5b8c7c11a4d1" "$WORK/calls"; check "calls altool --upload-app with the key id + issuer" "$?"
grep -q "KEYFILE present mode=600 content=-----BEGIN PRIVATE KEY-----FAKE" "$WORK/calls"; check "the .p8 is in place, owner-only, during the upload" "$?"
[ ! -e "$WORK/home/.appstoreconnect/private_keys/AuthKey_ABC123DEFG.p8" ]; check "the .p8 is deleted afterwards" "$?"
! grep -q "FAKE" <<<"$OUT"; check "the key is never echoed" "$?"

echo "TestFlight 2: an altool rejection fails the job and still removes the key"
run "$TESTFLIGHT" "${TF_ENV[@]}" STUB_ALTOOL_FAIL=1
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"
grep -q "must be higher" <<<"$OUT"; check "prints altool's error" "$?"
[ ! -e "$WORK/home/.appstoreconnect/private_keys/AuthKey_ABC123DEFG.p8" ]; check "the .p8 is deleted on failure too" "$?"

echo "TestFlight 3: missing secret / malformed key id / missing .ipa fail before altool runs"
run "$TESTFLIGHT" "${TF_ENV[@]}" ASC_API_KEY_P8=
[ "$RC" -ne 0 ]; check "no ASC_API_KEY_P8 exits non-zero" "$?"
grep -q "ASC_API_KEY_P8" <<<"$OUT"; check "names the missing secret" "$?"
run "$TESTFLIGHT" "${TF_ENV[@]}" ASC_KEY_ID='../../x'
[ "$RC" -ne 0 ]; check "a key id that is not alphanumeric exits non-zero" "$?"
run "$TESTFLIGHT" "${TF_ENV[@]}" IPA="$WORK/missing.ipa"
[ "$RC" -ne 0 ]; check "a missing .ipa exits non-zero" "$?"
! grep -q "altool" "$WORK/calls"; check "altool never ran" "$?"

echo "Shell: the iOS Info.plist answers export compliance, so an unattended TestFlight upload is not held"
PLIST="$ROOT/src/HotDice.Shell/Platforms/iOS/Info.plist"
python3 -c "import plistlib,sys; d=plistlib.load(open(sys.argv[1],'rb')); sys.exit(0 if d.get('ITSAppUsesNonExemptEncryption') is False else 1)" "$PLIST"
check "ITSAppUsesNonExemptEncryption is false (HTTPS via the OS only — exempt)" "$?"

echo ""
if [ "$fail" = "0" ]; then echo "All mobile-release tests passed."; else echo "FAILURES above."; fi
exit "$fail"
