#!/usr/bin/env bash
#
# Guards the saved telemetry queries (#224). The .kql files under docs/telemetry/queries are the
# single source of truth: the catalogue (docs/telemetry/README.md) documents them and the Azure
# Monitor Workbook (infra/modules/telemetry-workbook.bicep) loads them with loadTextContent, so
# neither can drift from the saved text. This test keeps the three in step, credential-free.
# Run locally with:  bash tests/scripts/telemetry-queries.test.sh
#
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
QUERIES="$ROOT/docs/telemetry/queries"
README="$ROOT/docs/telemetry/README.md"
MODULE="$ROOT/infra/modules/telemetry-workbook.bicep"

fail=0
check() { # check <description> <condition-result(0=pass)>
  if [ "$2" = "0" ]; then echo "  ✓ $1"; else echo "  ✗ $1"; fail=1; fi
}

shopt -s nullglob
files=("$QUERIES"/*.kql)

echo "Test 1: the saved queries, the catalogue and the workbook module exist"
[ "${#files[@]}" -gt 0 ]; check "docs/telemetry/queries holds at least one .kql file" "$?"
[ -f "$README" ]; check "docs/telemetry/README.md exists" "$?"
[ -f "$MODULE" ]; check "infra/modules/telemetry-workbook.bicep exists" "$?"

echo "Test 2: every job the issue lists has saved queries"
for job in usage diagnostics performance; do
  matches=("$QUERIES/$job"-*.kql)
  [ "${#matches[@]}" -gt 0 ]; check "at least one $job-*.kql" "$?"
done

echo "Test 3: every query is documented, sourced and free of pre-migration names"
for f in "${files[@]}"; do
  name="$(basename "$f")"
  grep -qF "queries/$name" "$README" 2>/dev/null; check "$name is linked from the catalogue" "$?"
  grep -q '^// Source: ' "$f"; check "$name cites the source file of the names it uses" "$?"
  # The issue was written before the Eventuous→Marten and Farkle→HotDice moves; neither name is
  # emitted any more (DomainEventTelemetryShould pins the HotDice prefix).
  ! grep -qE '"Farkle\.|eventstore\.' "$f"; check "$name uses no Farkle.* / eventstore.* names" "$?"
done

echo "Test 4: the workbook shows every live query and no dormant one"
for f in "${files[@]}"; do
  name="$(basename "$f")"
  if [[ "$name" == dormant-* ]]; then
    ! grep -qF "queries/$name'" "$MODULE" 2>/dev/null; check "$name (dormant) is not in the workbook" "$?"
  else
    grep -qF "loadTextContent('../../docs/telemetry/queries/$name')" "$MODULE" 2>/dev/null
    check "$name is loaded by the workbook module" "$?"
  fi
done

echo "Test 5: the workbook module loads only files that exist"
if [ -f "$MODULE" ]; then
  while IFS= read -r rel; do
    [ -f "$ROOT/infra/modules/$rel" ]; check "$rel exists" "$?"
  done < <(grep -oE "loadTextContent\('[^']+'\)" "$MODULE" | sed -E "s/loadTextContent\('([^']+)'\)/\1/")
fi

echo
if [ "$fail" = "0" ]; then echo "All telemetry-query checks passed."; else echo "Telemetry-query checks FAILED."; fi
exit "$fail"
