#!/usr/bin/env bash
#
# Tests for .github/scripts/select-xcode.sh — picks the Xcode the installed .NET iOS workload
# requires (#339). Driven entirely through its environment seams (fake packs dir, fake
# /Applications, a recording stand-in for xcode-select), so it runs on Linux.
# Run locally with:  bash tests/scripts/select-xcode.test.sh
#
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
SELECT="$ROOT/.github/scripts/select-xcode.sh"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

fail=0
check() { # check <description> <condition-result>
  if [ "$2" = "0" ]; then echo "  ✓ $1"; else echo "  ✗ $1"; fail=1; fi
}

# Lay down an iOS SDK pack that recommends the given Xcode version.
add_pack() { # <root> <pack-suffix> <pack-version> <xcode>
  local dir="$1/packs/Microsoft.iOS.Sdk.$2/$3/targets"
  mkdir -p "$dir"
  cat > "$dir/Microsoft.iOS.Sdk.Versions.props" <<XML
<Project>
	<PropertyGroup>
		<_PackageVersion>$3</_PackageVersion>
		<RecommendedXcodeVersion>$4</RecommendedXcodeVersion>
		<_RecommendedXcodeVersion>\$(RecommendedXcodeVersion)</_RecommendedXcodeVersion>
	</PropertyGroup>
</Project>
XML
}
add_xcode() { mkdir -p "$1/Applications/$2/Contents/Developer"; } # <root> <app-name>

# A stand-in for `sudo xcode-select -s <dir>`: records the directory it is given as its LAST
# argument, exactly where the real command takes it.
cat > "$WORK/record.sh" <<'SH'
#!/usr/bin/env bash
printf '%s' "${@: -1}" > "$1"
SH
chmod +x "$WORK/record.sh"

# Runs the script against a fake machine.
run() { # <root> [extra env assignments...]
  local root="$1"; shift
  rm -f "$root/selected"
  env DOTNET_ROOT="$root" XCODE_APPLICATIONS_DIR="$root/Applications" \
      XCODE_SELECT_CMD="$WORK/record.sh $root/selected" "$@" bash "$SELECT"
}

echo "Test 1: selects the Xcode recommended by the NEWEST installed iOS SDK pack"
M="$WORK/m1"
add_pack "$M" net10.0_26.0 26.0.11017 26.0
add_pack "$M" net10.0_27.2 27.2.10029 27.2
add_pack "$M" net9.0_26.5  26.5.9004  26.5      # another TFM's pack must not win
add_xcode "$M" Xcode_27.1.app; add_xcode "$M" Xcode_27.2.app; add_xcode "$M" Xcode_26.0.app
run "$M" TARGET_FRAMEWORK=net10.0 >/dev/null 2>&1; rc=$?
[ "$rc" -eq 0 ]; check "exits 0" $?
[ "$(cat "$M/selected" 2>/dev/null)" = "$M/Applications/Xcode_27.2.app/Contents/Developer" ]
check "xcode-select pointed at Xcode 27.2" $?

echo "Test 2: versions compare numerically (27.10 is newer than 27.2)"
M="$WORK/m2"
add_pack "$M" net10.0_27.2  27.2.10029  27.2
add_pack "$M" net10.0_27.10 27.10.10001 27.10
add_xcode "$M" Xcode_27.2.app; add_xcode "$M" Xcode_27.10.app
run "$M" TARGET_FRAMEWORK=net10.0 >/dev/null 2>&1
[ "$(cat "$M/selected" 2>/dev/null)" = "$M/Applications/Xcode_27.10.app/Contents/Developer" ]
check "picked 27.10" $?

echo "Test 3: a patch-level Xcode satisfies a major.minor requirement (26.4 → Xcode_26.4.1.app)"
M="$WORK/m3"
add_pack "$M" net10.0_26.4 26.4.10000 26.4
add_xcode "$M" Xcode_26.4.1.app; add_xcode "$M" Xcode_26.5.app
run "$M" TARGET_FRAMEWORK=net10.0 >/dev/null 2>&1
[ "$(cat "$M/selected" 2>/dev/null)" = "$M/Applications/Xcode_26.4.1.app/Contents/Developer" ]
check "picked the 26.4.x install" $?

echo "Test 4: an x.0 requirement matches the bare-major install name (27.0 → Xcode_27.app)"
M="$WORK/m4"
add_pack "$M" net10.0_27.0 27.0.10000 27.0
add_xcode "$M" Xcode_27.app; add_xcode "$M" Xcode_27.1.app
run "$M" TARGET_FRAMEWORK=net10.0 >/dev/null 2>&1
[ "$(cat "$M/selected" 2>/dev/null)" = "$M/Applications/Xcode_27.app/Contents/Developer" ]
check "picked Xcode_27.app" $?

echo "Test 5: the required Xcode is missing → fail, naming what is needed and what is installed"
M="$WORK/m5"
add_pack "$M" net10.0_27.1 27.1.10018 27.1
add_xcode "$M" Xcode_26.6.app; add_xcode "$M" Xcode_26.5.app
out="$(run "$M" TARGET_FRAMEWORK=net10.0 2>&1)"; rc=$?
[ "$rc" -ne 0 ]; check "non-zero exit" $?
[ ! -f "$M/selected" ]; check "xcode-select not called" $?
printf '%s' "$out" | grep -q '27.1'; check "names the required version" $?
printf '%s' "$out" | grep -q 'Xcode_26.6.app'; check "lists the installed Xcodes" $?

echo "Test 6: no iOS SDK pack installed → fail with a clear message"
M="$WORK/m6"; mkdir -p "$M/packs"; add_xcode "$M" Xcode_27.1.app
out="$(run "$M" TARGET_FRAMEWORK=net10.0 2>&1)"; rc=$?
[ "$rc" -ne 0 ]; check "non-zero exit" $?
printf '%s' "$out" | grep -qi 'no .*iOS SDK pack'; check "says no pack was found" $?

if [ "$fail" -ne 0 ]; then echo "FAILED"; exit 1; fi
echo "All select-xcode tests passed."
