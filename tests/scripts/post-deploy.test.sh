#!/usr/bin/env bash
#
# Tests for the post-deployment smoke scripts shared by the web and mobile smokes (#345):
#   .github/scripts/wait-ready.sh             — poll /health/ready before driving anything
#   .github/scripts/appinsights-smoke-link.sh — the App Insights window link in the run summary
#   .github/scripts/post-deploy-target.sh     — which deployed URL the mobile smoke drives (or skip)
#
# `curl` and `az` are fakes on PATH that record their arguments and answer with canned responses,
# so this runs anywhere with no Azure access and no deployed app. Run locally with:
#   bash tests/scripts/post-deploy.test.sh
#
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
WAIT="$ROOT/.github/scripts/wait-ready.sh"
LINK="$ROOT/.github/scripts/appinsights-smoke-link.sh"
TARGET="$ROOT/.github/scripts/post-deploy-target.sh"

WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
STUBS="$WORK/stubs"; mkdir -p "$STUBS"

fail=0
check() { # check <description> <condition-result(0=pass)>
  if [ "$2" = "0" ]; then echo "  ✓ $1"; else echo "  ✗ $1"; fail=1; fi
}

# run <script> <VAR=val ...> — stubs first on PATH; output in $OUT, rc in $RC, outputs in $GH_OUT,
# the job summary in $SUMMARY.
run() {
  local script="$1"; shift
  : > "$WORK/github_output"; : > "$WORK/summary"; : > "$WORK/calls"; rm -f "$WORK/count"
  OUT="$(env PATH="$STUBS:$PATH" GITHUB_OUTPUT="$WORK/github_output" GITHUB_STEP_SUMMARY="$WORK/summary" \
    CALLS="$WORK/calls" STUB_DIR="$WORK" "$@" bash "$script" 2>&1)"; RC=$?
  GH_OUT="$(cat "$WORK/github_output")"
  SUMMARY="$(cat "$WORK/summary")"
}
has_output() { grep -qx "$1" <<<"$GH_OUT"; }

# ── stub: curl — succeeds once it has been called STUB_READY_AFTER times (never when unset) ─────
cat > "$STUBS/curl" <<'EOF'
#!/usr/bin/env bash
echo "curl $*" >> "$CALLS"
n=$(( $(cat "$STUB_DIR/count" 2>/dev/null || echo 0) + 1 )); echo "$n" > "$STUB_DIR/count"
if [ -n "${STUB_READY_AFTER:-}" ] && [ "$n" -ge "$STUB_READY_AFTER" ]; then exit 0; fi
echo "curl: (22) The requested URL returned error: 503" >&2
exit 22
EOF
chmod +x "$STUBS/curl"

echo "Ready 1: a deployment that answers 200 at once passes on the first probe"
run "$WAIT" BASE_URL=https://app.example.net STUB_READY_AFTER=1 READY_INTERVAL_SECONDS=0
check "exits 0" "$RC"
grep -q "https://app.example.net/health/ready" "$WORK/calls"; check "probes /health/ready on the deployed URL" "$?"
[ "$(cat "$WORK/count")" = "1" ]; check "probes exactly once" "$?"

echo "Ready 2: a deployment that settles after a few probes passes once it is ready"
run "$WAIT" BASE_URL=https://app.example.net/ STUB_READY_AFTER=3 READY_INTERVAL_SECONDS=0 READY_TIMEOUT_SECONDS=60
check "exits 0" "$RC"
[ "$(cat "$WORK/count")" = "3" ]; check "keeps probing until ready" "$?"
! grep -q "net//health" "$WORK/calls"; check "a trailing slash on the URL does not double up" "$?"

echo "Ready 3: a deployment that never settles fails with a clear message"
run "$WAIT" BASE_URL=https://app.example.net READY_INTERVAL_SECONDS=0 READY_TIMEOUT_SECONDS=0
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"
grep -q "::error.*not ready.*https://app.example.net/health/ready.*0s" <<<"$OUT"; check "names the URL and how long it waited" "$?"

echo "Ready 4: a missing or malformed URL is rejected before any probe"
run "$WAIT" BASE_URL=
[ "$RC" -ne 0 ]; check "an empty BASE_URL exits non-zero" "$?"
run "$WAIT" BASE_URL='app.example.net; rm -rf /'
[ "$RC" -ne 0 ]; check "a URL without http(s):// exits non-zero" "$?"
[ ! -s "$WORK/calls" ]; check "no probe made" "$?"

# ── stub: az ─────────────────────────────────────────────────────────────────────────────────────
# STUB_AI_ID empty → the component cannot be resolved (least-privilege identity / no login).
cat > "$STUBS/az" <<'EOF'
#!/usr/bin/env bash
echo "az $*" >> "$CALLS"
case "$*" in
  "extension add"*) exit 0 ;;
  *"component show -g"*) [ -n "${STUB_AI_ID:-}" ] && echo "$STUB_AI_ID"; exit 0 ;;
  *"component show --ids"*) [ -n "${STUB_APP_ID:-}" ] && echo "$STUB_APP_ID"; exit 0 ;;
  *"app-insights query"*) [ -n "${STUB_QUERY_FAIL:-}" ] && { echo "Forbidden" >&2; exit 1; }; printf 'request\t12\n'; exit 0 ;;
  *) echo "unexpected az call: $*" >&2; exit 2 ;;
esac
EOF
chmod +x "$STUBS/az"

AI="/subscriptions/s/resourceGroups/rg-hotdice/providers/microsoft.insights/components/ai-hotdice"
LINK_ENV=(BASE_URL=https://app.example.net AZURE_RESOURCE_GROUP=rg-hotdice TENANT_ID=tenant-1
          START_EPOCH=1765540800 END_EPOCH=1765541100)   # 2025-12-12T12:00:00Z → 12:05:00Z

echo "Link 1: a resolvable component gets the padded window, the KQL and a Logs deep link"
run "$LINK" "${LINK_ENV[@]}" STUB_AI_ID="$AI" STUB_APP_ID=app-guid SMOKE_LABEL="Post-deploy mobile smoke"
check "exits 0" "$RC"
grep -q "^## Post-deploy mobile smoke telemetry (App Insights)" <<<"$SUMMARY"; check "headed with the smoke's label" "$?"
grep -q '2025-12-12T11:58:00.000Z.*2025-12-12T12:10:00.000Z' <<<"$SUMMARY"; check "window padded -2 min / +5 min for ingestion" "$?"
grep -q "union requests, pageViews, customEvents, exceptions, dependencies" <<<"$SUMMARY"; check "prints the KQL" "$?"
grep -q "LogsBlade/resourceId/%2Fsubscriptions%2Fs%2FresourceGroups%2Frg-hotdice" <<<"$SUMMARY"; check "deep link carries the encoded component id" "$?"
grep -q "timespan/2025-12-12T11:58:00.000Z%2F2025-12-12T12:10:00.000Z" <<<"$SUMMARY"; check "deep link is scoped to the window" "$?"
grep -q "portal.azure.com#@tenant-1/" <<<"$SUMMARY"; check "deep link targets the tenant" "$?"
grep -q "request	12" <<<"$SUMMARY"; check "includes the best-effort live counts" "$?"

echo "Link 2: the default label keeps the web smoke's existing heading"
run "$LINK" "${LINK_ENV[@]}" STUB_AI_ID="$AI"
grep -q "^## Post-deploy telemetry (App Insights)" <<<"$SUMMARY"; check "## Post-deploy telemetry (App Insights)" "$?"

echo "Link 3: an unresolvable component (or no Azure login) still prints the window + KQL, and never fails"
run "$LINK" "${LINK_ENV[@]}" STUB_AI_ID=
check "exits 0" "$RC"
grep -q "paste the query above into the Logs blade" <<<"$SUMMARY"; check "tells the reader to paste the query" "$?"
grep -q "2025-12-12T11:58:00.000Z" <<<"$SUMMARY"; check "still prints the window" "$?"

echo "Link 4: a live query the identity may not run does not fail the step"
run "$LINK" "${LINK_ENV[@]}" STUB_AI_ID="$AI" STUB_APP_ID=app-guid STUB_QUERY_FAIL=1
check "exits 0" "$RC"
grep -q "query unavailable" <<<"$SUMMARY"; check "says the live query is unavailable" "$?"

echo "Link 5: a smoke that died before recording its start still gets a window ending at its end"
run "$LINK" BASE_URL=https://app.example.net AZURE_RESOURCE_GROUP=rg-hotdice TENANT_ID=t START_EPOCH= END_EPOCH=1765541100
check "exits 0" "$RC"
grep -q '2025-12-12T12:03:00.000Z.*2025-12-12T12:10:00.000Z' <<<"$SUMMARY"; check "the window falls back to the end time" "$?"

echo "Target 1: a backend roll that produced a URL → drive it"
echo "https://ca-hotdice-web.example.azurecontainerapps.io" > "$WORK/deployed-url.txt"
run "$TARGET" URL_FILE="$WORK/deployed-url.txt"
check "exits 0" "$RC"
has_output "base_url=https://ca-hotdice-web.example.azurecontainerapps.io"; check "outputs the deployed URL" "$?"
has_output "run=true"; check "run=true" "$?"

echo "Target 2: a manual dispatch URL wins over the artifact"
run "$TARGET" DISPATCH_URL=https://staging.example.net/ URL_FILE="$WORK/deployed-url.txt"
has_output "base_url=https://staging.example.net"; check "uses the dispatched URL (trailing slash trimmed)" "$?"

echo "Target 3: no URL (the workload was not provisioned, so the roll skipped) → skip with a notice"
run "$TARGET" URL_FILE="$WORK/missing.txt"
check "exits 0 (a skip, not a red run)" "$RC"
has_output "run=false"; check "run=false" "$?"
grep -q "::notice" <<<"$OUT"; check "says why with a notice" "$?"

echo "Target 4: a URL that is not http(s) is refused"
echo "javascript:alert(1)" > "$WORK/bad.txt"
run "$TARGET" URL_FILE="$WORK/bad.txt"
[ "$RC" -ne 0 ]; check "exits non-zero" "$?"

echo ""
if [ "$fail" = "0" ]; then echo "All post-deploy tests passed."; else echo "FAILURES above."; fi
exit "$fail"
