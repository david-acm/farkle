#!/usr/bin/env bash
#
# Store release (#340): upload a signed .ipa to App Store Connect (it then appears in TestFlight
# after Apple's processing) with Xcode's own `altool`, authenticated by an App Store Connect API key.
#
# altool ships with Xcode on every macOS runner, so this adds no third-party action that would see
# the key. The key (.p8 text, a GitHub environment secret) is written to the directory altool reads
# (~/.appstoreconnect/private_keys/AuthKey_<KEY_ID>.p8), owner-only, and deleted on exit — success
# or failure. Tested with a stubbed xcrun in tests/scripts/mobile-release.test.sh.
#
# Inputs (env):
#   ASC_KEY_ID      required — App Store Connect API key id (10 alphanumerics)
#   ASC_ISSUER_ID   required — App Store Connect issuer id (UUID)
#   ASC_API_KEY_P8  required — the private key's text (-----BEGIN PRIVATE KEY----- …)
#   IPA             required — path to the signed .ipa
#
set -euo pipefail

die() { echo "::error title=TestFlight upload::$*" >&2; exit 1; }

ASC_KEY_ID="${ASC_KEY_ID:-}"
ASC_ISSUER_ID="${ASC_ISSUER_ID:-}"
ASC_API_KEY_P8="${ASC_API_KEY_P8:-}"
IPA="${IPA:-}"

[ -n "$ASC_API_KEY_P8" ] || die "ASC_API_KEY_P8 is empty — add it as a secret of the 'testflight' environment (docs/mobile-store-release.md)"
[[ "$ASC_KEY_ID" =~ ^[A-Za-z0-9]+$ ]] || die "ASC_KEY_ID must be alphanumeric"
[[ "$ASC_ISSUER_ID" =~ ^[A-Za-z0-9-]+$ ]] || die "ASC_ISSUER_ID must be a UUID"
[ -f "$IPA" ] || die "ipa not found: $IPA"

key_dir="$HOME/.appstoreconnect/private_keys"
key_file="$key_dir/AuthKey_${ASC_KEY_ID}.p8"
trap 'rm -f "$key_file"' EXIT
mkdir -p "$key_dir"
( umask 077 && printf '%s\n' "$ASC_API_KEY_P8" > "$key_file" )

echo "Uploading $(basename "$IPA") to App Store Connect (key $ASC_KEY_ID)…"
if ! out="$(xcrun altool --upload-app -f "$IPA" -t ios --apiKey "$ASC_KEY_ID" --apiIssuer "$ASC_ISSUER_ID" --output-format json 2>&1)"; then
  echo "$out" >&2
  die "altool rejected the upload (see above)"
fi
echo "$out"
echo "Uploaded. The build appears in TestFlight once App Store Connect finishes processing it."
