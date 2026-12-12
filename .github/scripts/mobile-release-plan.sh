#!/usr/bin/env bash
#
# Store release (#340), step 2: per store, decide RELEASE, SKIP (with a notice), or FAIL.
#
# The principle (same as the signed-build workflows): before the store accounts exist the release
# workflow must stay green and upload nothing. So:
#   * no credentials configured            → skip with a ::notice naming what to set
#   * credentials only half configured     → fail (a typo, not an absent account)
#   * nothing store-ready to upload        → skip with a ::notice (unsigned / debug-signed / expired)
#   * configured + a store-ready artifact  → ready; the gated upload job runs after approval
#
# Only non-secret REPOSITORY VARIABLES are inspected here — this job runs before the approval gate,
# so it never sees the store secrets (those live in the gated environments).
#
# Inputs (env):
#   ASC_KEY_ID, ASC_ISSUER_ID                  App Store Connect API key id + issuer id (variables)
#   PLAY_WORKLOAD_IDENTITY_PROVIDER,
#   PLAY_SERVICE_ACCOUNT_EMAIL                 Google Play publisher via Workload Identity Federation
#   IOS_ARTIFACT, ANDROID_ARTIFACT             artifact names from mobile-release-resolve.sh (may be empty)
#   AAB_DIR                                    where the Android artifact was downloaded
#   STORES                                     both (default) | ios | android
#   REPO                                       owner/name — to check each store's environment gate (gh)
#
# Outputs (`key=value` on stdout and $GITHUB_OUTPUT): ios_ready, android_ready, android_aab
# Also appends a table to $GITHUB_STEP_SUMMARY.
#
set -euo pipefail

STORES="${STORES:-both}"
ASC_KEY_ID="${ASC_KEY_ID:-}"
ASC_ISSUER_ID="${ASC_ISSUER_ID:-}"
PLAY_WORKLOAD_IDENTITY_PROVIDER="${PLAY_WORKLOAD_IDENTITY_PROVIDER:-}"
PLAY_SERVICE_ACCOUNT_EMAIL="${PLAY_SERVICE_ACCOUNT_EMAIL:-}"
IOS_ARTIFACT="${IOS_ARTIFACT:-}"
ANDROID_ARTIFACT="${ANDROID_ARTIFACT:-}"
AAB_DIR="${AAB_DIR:-}"
REPO="${REPO:-}"

readonly RUNBOOK="docs/mobile-store-release.md"

die() { echo "::error title=Mobile release::$*" >&2; exit 1; }
emit() {
  echo "$1=$2"
  [ -n "${GITHUB_OUTPUT:-}" ] && echo "$1=$2" >> "$GITHUB_OUTPUT"
  return 0
}
notice() { echo "::notice title=$1::$2"; }

case "$STORES" in both|ios|android) ;; *) die "STORES must be both, ios or android, got '$STORES'" ;; esac

# Both-or-neither: returns 0 when configured, 1 when not; dies on half.
configured() { # configured <name1> <value1> <name2> <value2>
  if [ -n "$2" ] && [ -n "$4" ]; then return 0; fi
  if [ -z "$2" ] && [ -z "$4" ]; then return 1; fi
  if [ -z "$2" ]; then die "$3 is set but $1 is not — set both repository variables ($RUNBOOK)"; fi
  die "$1 is set but $3 is not — set both repository variables ($RUNBOOK)"
}

# Fail closed on the approval gate. GitHub creates a missing environment on first use WITHOUT any
# protection, so a store whose environment does not exist yet (or has no required reviewer) would
# upload unapproved. Returns 0 only when the environment has a required-reviewers rule.
gated() { # gated <environment>
  local n
  if ! n="$(gh api "repos/$REPO/environments/$1" \
      --jq '[.protection_rules[]? | select(.type == "required_reviewers")] | length' 2>/dev/null)"; then
    echo "::warning title=Approval gate missing::Environment '$1' does not exist (or cannot be read). Create it with a required reviewer before enabling this store ($RUNBOOK). Not uploading."
    return 1
  fi
  if [ "${n:-0}" -lt 1 ]; then
    echo "::warning title=Approval gate missing::Environment '$1' has no required reviewer rule. Add one ($RUNBOOK). Not uploading ungated."
    return 1
  fi
  return 0
}

# ── iOS → TestFlight ─────────────────────────────────────────────────────────────────────────────
ios_ready=false
if [ "$STORES" = "android" ]; then
  ios_reason="not selected"
elif ! configured ASC_KEY_ID "$ASC_KEY_ID" ASC_ISSUER_ID "$ASC_ISSUER_ID"; then
  ios_reason="App Store Connect API key not configured"
  notice "TestFlight skipped" "Set the ASC_KEY_ID + ASC_ISSUER_ID repository variables and the ASC_API_KEY_P8 secret in the 'testflight' environment to enable uploads ($RUNBOOK)."
elif [ -z "$IOS_ARTIFACT" ]; then
  ios_reason="no .ipa in the build (iOS signing secrets absent, or the artifact expired)"
  notice "TestFlight skipped" "The build has no signed .ipa artifact — configure the iOS signing secrets (docs/mobile-signing-secrets.md) or pick a build less than 14 days old."
elif ! gated testflight; then
  ios_reason="environment 'testflight' has no required reviewer"
else
  ios_ready=true
  ios_reason="ready: $IOS_ARTIFACT"
fi

# ── Android → Google Play internal track ────────────────────────────────────────────────────────
android_ready=false
android_aab=""
if [ "$STORES" = "ios" ]; then
  android_reason="not selected"
elif ! configured PLAY_WORKLOAD_IDENTITY_PROVIDER "$PLAY_WORKLOAD_IDENTITY_PROVIDER" \
                  PLAY_SERVICE_ACCOUNT_EMAIL "$PLAY_SERVICE_ACCOUNT_EMAIL"; then
  android_reason="Play publisher not configured"
  notice "Google Play skipped" "Set the PLAY_WORKLOAD_IDENTITY_PROVIDER + PLAY_SERVICE_ACCOUNT_EMAIL repository variables to enable uploads ($RUNBOOK)."
elif [ -z "$ANDROID_ARTIFACT" ]; then
  android_reason="no .aab artifact (expired?)"
  notice "Google Play skipped" "The build has no .aab artifact — pick a build less than 14 days old."
else
  aab="$(find "${AAB_DIR:-.}" -maxdepth 2 -name '*.aab' -print -quit 2>/dev/null || true)"
  if [ -z "$aab" ]; then
    android_reason="artifact $ANDROID_ARTIFACT contained no .aab"
    notice "Google Play skipped" "$android_reason"
  else
    # Play rejects unsigned bundles and bundles signed with the Android debug certificate (which is
    # what a Release publish without the upload keystore produces).
    cert="$(keytool -printcert -jarfile "$aab" 2>&1 || true)"
    if ! grep -q "Owner:" <<<"$cert"; then
      android_reason="the .aab is unsigned"
      notice "Google Play skipped" "The .aab is unsigned — configure the Android upload keystore secrets (docs/mobile-signing-secrets.md)."
    elif grep -q "CN=Android Debug" <<<"$cert"; then
      android_reason="the .aab is debug-signed"
      notice "Google Play skipped" "The .aab is signed with the Android debug certificate — configure the Android upload keystore secrets (docs/mobile-signing-secrets.md)."
    elif ! gated google-play-internal; then
      android_reason="environment 'google-play-internal' has no required reviewer"
    else
      android_ready=true
      android_aab="$(basename "$aab")"
      android_reason="ready: $ANDROID_ARTIFACT"
    fi
  fi
fi

emit ios_ready "$ios_ready"
emit android_ready "$android_ready"
emit android_aab "$android_aab"

if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
  {
    echo "### Mobile store release plan"
    echo ""
    echo "| Store | Release? | Why |"
    echo "|---|---|---|"
    echo "| TestFlight (iOS) | $ios_ready | $ios_reason |"
    echo "| Google Play internal (Android) | $android_ready | $android_reason |"
    echo ""
    echo "A ready store waits for approval in its environment (\`testflight\` / \`google-play-internal\`)."
  } >> "$GITHUB_STEP_SUMMARY"
fi
