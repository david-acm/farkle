#!/usr/bin/env bash
#
# Tests for tests/scripts/run-local.sh — the one-command local run loop (#342). The device and
# simulator steps can't run on a CI Linux runner, so dotnet/adb/xcrun/docker/curl are stubs that
# record their calls; this proves the plan (device pinning, the backend URL baked per platform,
# backend reuse, cleanup, and the failure messages). The real backend boot is exercised by hand —
# see docs/mobile-local-loop.md.
# Run locally with:  bash tests/scripts/run-local.test.sh
#
set -uo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
SUT="$REPO_ROOT/tests/scripts/run-local.sh"
WORK="$(mktemp -d)"; trap 'rm -rf "$WORK"' EXIT

fail=0
check() { # check <description> <condition-result(0=pass)>
  if [ "$2" = "0" ]; then echo "  ✓ $1"; else echo "  ✗ $1"; fail=1; fi
}

mkdir -p "$WORK/bin"
stub() { # stub <name> <body>
  printf '#!/usr/bin/env bash\necho "%s $*" >> "$CALLS"\n%s\n' "$1" "$2" > "$WORK/bin/$1"; chmod +x "$WORK/bin/$1"
}
stub dotnet 'case "$1" in run) [ "${STUB_BACKEND:-ok}" = dies ] && exit 1; touch "$UP"; sleep 30 ;; esac; exit 0'
stub curl   '[ -f "$UP" ] && exit 0; exit 7'
stub docker 'exit 0'
stub adb    'if [ "$1" = devices ]; then echo "List of devices attached"; printf "%b" "${STUB_ADB:-}"; fi; exit 0'
stub xcrun  'echo "-- iOS 18.0 --"; [ -n "${STUB_SIM:-}" ] && echo "    iPhone 16 (${STUB_SIM}) (Booted) "; exit 0'

# go <args…> — run the script with the stubs; captures $OUT (stdout+stderr), $RC, and $CALLS.
go() {
  : > "$WORK/calls"; rm -f "$WORK/up"
  OUT="$(env CALLS="$WORK/calls" UP="$WORK/up" DOTNET="$WORK/bin/dotnet" ADB="$WORK/bin/adb" \
    XCRUN="$WORK/bin/xcrun" DOCKER="$WORK/bin/docker" CURL="$WORK/bin/curl" \
    HOTDICE_PG="${PG-Host=stub}" HOTDICE_READY_TIMEOUT="${READY:-6}" \
    bash "$SUT" "$@" 2>&1)"; RC=$?
  CALLS="$(cat "$WORK/calls")"
}

echo "Test 1: no target, an unknown argument, or two targets → usage, exit 2"
go;                 [ "$RC" = 2 ]; check "no target" "$?"
go web --bogus;     [ "$RC" = 2 ] && echo "$OUT" | grep -q 'unknown argument'; check "unknown argument" "$?"
go web android;     [ "$RC" = 2 ]; check "two targets" "$?"
go --help;          [ "$RC" = 0 ] && echo "$OUT" | grep -q 'run-local.sh android'; check "--help prints usage" "$?"

echo "Test 2: android on an emulator bakes the 10.0.2.2 host loopback and pins the device"
STUB_ADB='emulator-5554\tdevice\n' go android --dry-run
check "exits 0" "$RC"
echo "$OUT" | grep -q -- '-p:HotDiceBackendUrl=http://10.0.2.2:5000'; check "bakes http://10.0.2.2:5000" "$?"
echo "$OUT" | grep -q -- '-p:AdbTarget=-s emulator-5554'; check "pins emulator-5554" "$?"
echo "$OUT" | grep -q -- '-t:Run -f net10.0-android'; check "builds+deploys+launches the android head" "$?"
! echo "$OUT" | grep -q 'reverse'; check "no adb reverse for an emulator" "$?"
! echo "$CALLS" | grep -qE '^dotnet (run|build)'; check "dry run executes no dotnet" "$?"

echo "Test 3: android on a physical device tunnels with adb reverse and bakes localhost"
STUB_ADB='R5CT1234\tdevice\n' go android --dry-run
echo "$OUT" | grep -q 'adb.* -s R5CT1234 reverse tcp:5000 tcp:5000'; check "adb reverse on the pinned device" "$?"
echo "$OUT" | grep -q -- '-p:HotDiceBackendUrl=http://localhost:5000'; check "bakes http://localhost:5000" "$?"

echo "Test 4: several devices → the first is pinned (with a note); HOTDICE_DEVICE overrides"
STUB_ADB='emulator-5554\tdevice\nemulator-5556\tdevice\n' go android --dry-run
echo "$OUT" | grep -q 'AdbTarget=-s emulator-5554' && echo "$OUT" | grep -q 'several devices'; check "first pinned + note" "$?"
HOTDICE_DEVICE=emulator-5556 STUB_ADB='emulator-5554\tdevice\nemulator-5556\tdevice\n' go android --dry-run
echo "$OUT" | grep -q 'AdbTarget=-s emulator-5556'; check "HOTDICE_DEVICE wins" "$?"

echo "Test 5: android with nothing attached fails before starting anything"
STUB_ADB='' go android
[ "$RC" = 1 ] && echo "$OUT" | grep -q 'no Android emulator/device'; check "clear error, exit 1" "$?"
! echo "$CALLS" | grep -q '^dotnet run'; check "backend was not started" "$?"

echo "Test 6: iOS needs macOS; on macOS it pins the booted simulator and bakes 127.0.0.1"
UNAME_S=Linux go ios --dry-run
[ "$RC" = 1 ] && echo "$OUT" | grep -q 'needs macOS'; check "refuses on Linux" "$?"
UNAME_S=Darwin STUB_SIM=11111111-2222-3333-4444-555555555555 go ios --dry-run
check "exits 0 on macOS" "$RC"
echo "$OUT" | grep -q -- '-p:_DeviceName=:v2:udid=11111111-2222-3333-4444-555555555555'; check "pins the booted simulator" "$?"
echo "$OUT" | grep -q -- '-p:HotDiceBackendUrl=http://127.0.0.1:5000'; check "bakes http://127.0.0.1:5000" "$?"
UNAME_S=Darwin STUB_SIM= go ios --dry-run
[ "$RC" = 1 ] && echo "$OUT" | grep -q 'no booted iOS simulator'; check "no simulator → clear error" "$?"

echo "Test 7: the backend boots with the CI gate's env, and --scripted-dice adds Dice__Scripted"
go web --dry-run --scripted-dice
echo "$OUT" | grep -q 'ASPNETCORE_URLS=http://0.0.0.0:5000'; check "listens on 0.0.0.0:5000" "$?"
echo "$OUT" | grep -q 'Auth__RequireAuthorization=false'; check "auth off" "$?"
echo "$OUT" | grep -q 'Dice__Scripted=true'; check "scripted dice" "$?"
HOTDICE_PORT=5099 go web --dry-run
echo "$OUT" | grep -q '0.0.0.0:5099'; check "HOTDICE_PORT moves it" "$?"

echo "Test 8: a real (stubbed) run starts the backend, waits for readiness, and stops it on exit"
( sleep 3; pkill -INT -f "bash $SUT web" ) & go web
echo "$OUT" | grep -q 'Backend: ready'; check "waited until /health/ready answered" "$?"
echo "$OUT" | grep -q 'stopped the backend'; check "stopped the backend it started" "$?"
! pgrep -f "$WORK/bin/dotnet run" >/dev/null; check "no orphaned backend process" "$?"

echo "Test 9: an already-healthy backend is reused (running twice is safe)"
: > "$WORK/calls"; touch "$WORK/up"
OUT="$(env CALLS="$WORK/calls" UP="$WORK/up" DOTNET="$WORK/bin/dotnet" CURL="$WORK/bin/curl" HOTDICE_PG=x bash "$SUT" web 2>&1)"
echo "$OUT" | grep -q 'reusing it'; check "says it is reusing it" "$?"
! grep -q '^dotnet run' "$WORK/calls"; check "did not start a second backend" "$?"

echo "Test 10: a backend that dies or never gets ready fails with a pointer to its log"
STUB_BACKEND=dies go web
[ "$RC" = 1 ] && echo "$OUT" | grep -q 'exited before it became ready'; check "dies → clear error" "$?"
stub curl 'exit 7'
READY=2 go web
[ "$RC" = 1 ] && echo "$OUT" | grep -q 'not ready after 2s'; check "timeout → clear error" "$?"
stub curl '[ -f "$UP" ] && exit 0; exit 7'

echo "Test 11: with no HOTDICE_PG and nothing on the port, it starts the compose Postgres and waits for it"
FREE=59432   # nothing listens here; the docker stub never opens it
PG= HOTDICE_PG_PORT=$FREE go web --dry-run
echo "$OUT" | grep -q 'docker compose up -d postgres'; check "plans docker compose up -d postgres" "$?"
PG= HOTDICE_PG_PORT=$FREE HOTDICE_PG_TIMEOUT=2 go web
[ "$RC" = 1 ] && echo "$OUT" | grep -q 'Postgres did not accept connections'; check "waits, then fails clearly" "$?"
! echo "$CALLS" | grep -q '^dotnet run'; check "never started the backend before Postgres was up" "$?"

echo "Test 12: the WebApp is built before the readiness clock starts"
go web --dry-run
echo "$OUT" | grep -q 'dotnet.* build src/WebApp/WebApp.csproj'; check "builds first" "$?"
echo "$OUT" | grep -q 'run --project src/WebApp/WebApp.csproj --no-launch-profile --no-build'; check "then runs with --no-build" "$?"

echo ""
if [ "$fail" = "0" ]; then echo "All run-local tests passed."; else echo "FAILURES above."; fi
exit "$fail"
