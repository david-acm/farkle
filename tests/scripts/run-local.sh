#!/usr/bin/env bash
# One command to run HotDice against a LOCAL backend (#342) — the mobile analogue of the reference
# app's start-local-api.sh offline mode. It makes sure Postgres is up, boots the real WebApp on plain
# http (or reuses one that is already healthy), then — for a mobile target — builds the MAUI shell
# with that backend's address baked in (-p:HotDiceBackendUrl, #336) and deploys + launches it on ONE
# pinned emulator/simulator/device. The backend stays in the foreground until Ctrl-C; only processes
# this script started are stopped.
#
#   tests/scripts/run-local.sh web        # backend + the WASM site → browse http://localhost:5000
#   tests/scripts/run-local.sh android    # + build/deploy/launch the shell on an Android emulator/device
#   tests/scripts/run-local.sh ios        # + build/deploy/launch the shell on a booted iOS simulator (macOS)
#   tests/scripts/run-local.sh <target> --dry-run      # print the plan, run nothing
#   tests/scripts/run-local.sh <target> --scripted-dice # every roll is six 1s (Dice:Scripted, #339)
#
# Env: HOTDICE_PORT (5000) · HOTDICE_PG_PORT (5432) · HOTDICE_PG (Identity/Marten connection string; default = the
# docker-compose Postgres from appsettings.Development.json) · HOTDICE_DEVICE (pin a UDID/serial;
# default = the only/first booted one) · HOTDICE_CONFIGURATION (Debug) · HOTDICE_READY_TIMEOUT (180 s)
# · HOTDICE_DOTNET_ARGS (extra args for every dotnet call, e.g. -p:NuGetAudit=false).
# Runbook: docs/mobile-local-loop.md · Tests: bash tests/scripts/run-local.test.sh
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$REPO_ROOT"

DOTNET="${DOTNET:-dotnet}"; ADB="${ADB:-adb}"; XCRUN="${XCRUN:-xcrun}"
DOCKER="${DOCKER:-docker}"; CURL="${CURL:-curl}"; UNAME_S="${UNAME_S:-$(uname -s)}"
PORT="${HOTDICE_PORT:-5000}"
CONFIGURATION="${HOTDICE_CONFIGURATION:-Debug}"
READY_TIMEOUT="${HOTDICE_READY_TIMEOUT:-180}"   # after the build — the build has no clock
PG_PORT="${HOTDICE_PG_PORT:-5432}"
PG_TIMEOUT="${HOTDICE_PG_TIMEOUT:-60}"
DEV_PG="Host=localhost;Port=${HOTDICE_PG_PORT:-5432};Database=farkle_identity;Username=farkle;Password=farkle_dev_password"
PG="${HOTDICE_PG:-$DEV_PG}"
OUT_DIR="$REPO_ROOT/test-results/local"
SHELL_CSPROJ="src/HotDice.Shell/HotDice.Shell.csproj"
EXTRA=(); [ -n "${HOTDICE_DOTNET_ARGS:-}" ] && read -r -a EXTRA <<< "$HOTDICE_DOTNET_ARGS"

usage() { sed -n '2,20p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; }
log() { printf '[run-local] %s\n' "$*"; }
die() { printf '[run-local] ERROR: %s\n' "$*" >&2; exit 1; }

TARGET=""; DRY=false; SCRIPTED=false
for arg in "$@"; do
  case "$arg" in
    web|android|ios) [ -z "$TARGET" ] || { usage >&2; exit 2; }; TARGET="$arg" ;;
    --dry-run) DRY=true ;;
    --scripted-dice) SCRIPTED=true ;;
    -h|--help) usage; exit 0 ;;
    *) printf '[run-local] unknown argument: %s\n\n' "$arg" >&2; usage >&2; exit 2 ;;
  esac
done
[ -n "$TARGET" ] || { usage >&2; exit 2; }

# run <cmd…> — execute, or just print it under --dry-run.
run() { if $DRY; then printf '  $ %s\n' "$*"; else "$@"; fi; }

# ── 0. Preconditions for the chosen target — fail fast, before starting anything. ────────────
command -v "$DOTNET" >/dev/null 2>&1 || $DRY || die "the .NET SDK is not on PATH (docs/remote-sessions.md)."
case "$TARGET" in
  ios)
    [ "$UNAME_S" = "Darwin" ] || die "the iOS target needs macOS with Xcode and the maui-ios workload (this is $UNAME_S)."
    command -v "$XCRUN" >/dev/null 2>&1 || die "xcrun not found — install Xcode."
    DEVICE="${HOTDICE_DEVICE:-$("$XCRUN" simctl list devices booted 2>/dev/null \
      | sed -n 's/.*(\([0-9A-Fa-f-]\{36\}\)) (Booted).*/\1/p' | head -n1)}"
    [ -n "$DEVICE" ] || die "no booted iOS simulator — boot one (xcrun simctl boot <udid>) or set HOTDICE_DEVICE."
    RID="iossimulator-$( [ "$(uname -m)" = "arm64" ] && echo arm64 || echo x64 )"
    # The simulator shares the Mac's network stack, so loopback reaches the backend directly.
    DEVICE_URL="http://127.0.0.1:$PORT"
    ;;
  android)
    command -v "$ADB" >/dev/null 2>&1 || die "adb not found — install the Android SDK platform-tools."
    mapfile_devices="$("$ADB" devices 2>/dev/null | awk 'NR>1 && $2=="device" {print $1}')"
    DEVICE="${HOTDICE_DEVICE:-$(printf '%s\n' "$mapfile_devices" | head -n1)}"
    [ -n "$DEVICE" ] || die "no Android emulator/device attached — start one (emulator -avd <name>) or set HOTDICE_DEVICE."
    count="$(printf '%s\n' "$mapfile_devices" | grep -c . || true)"
    [ -n "${HOTDICE_DEVICE:-}" ] || [ "$count" -le 1 ] \
      || log "several devices attached ($count) — pinned $DEVICE; set HOTDICE_DEVICE to choose."
    # Emulators reach the host loopback at 10.0.2.2; a physical device gets an adb reverse tunnel so
    # its own localhost:PORT is the host's. network_security_config.xml allows cleartext to exactly
    # those two hosts.
    case "$DEVICE" in emulator-*) DEVICE_URL="http://10.0.2.2:$PORT"; REVERSE=false ;;
                      *)          DEVICE_URL="http://localhost:$PORT"; REVERSE=true ;; esac
    ;;
esac

$DRY && log "dry run — the plan for '$TARGET':"
BACKEND_PID=""
# `dotnet run` hosts the app in a child process, so stop the children first or the app is orphaned
# (and keeps the port) — the case the reference app's offline-mode script learned the hard way.
cleanup() {
  [ -n "$BACKEND_PID" ] || return 0
  pkill -TERM -P "$BACKEND_PID" 2>/dev/null || true
  kill "$BACKEND_PID" 2>/dev/null && log "stopped the backend ($BACKEND_PID)"
  BACKEND_PID=""; true
}
trap cleanup EXIT
trap 'exit 130' INT TERM

healthy() { "$CURL" -sf -o /dev/null "http://localhost:$PORT/health/ready" 2>/dev/null; }

# ── 1. Postgres. ─────────────────────────────────────────────────────────────────────────────
pg_up() { (exec 3<>"/dev/tcp/127.0.0.1/$PG_PORT") 2>/dev/null; }
if [ -n "${HOTDICE_PG:-}" ]; then
  log "Postgres: using HOTDICE_PG"
elif pg_up; then
  log "Postgres: something is already listening on :$PG_PORT — using it with the development credentials"
else
  command -v "$DOCKER" >/dev/null 2>&1 \
    || die "nothing on :$PG_PORT and docker is not installed — start Postgres or set HOTDICE_PG."
  log "Postgres: starting the docker-compose service"
  run env POSTGRES_PASSWORD=farkle_dev_password "$DOCKER" compose up -d postgres
  # Wait for TCP before booting the backend: Identity's Migrate() at startup has no retry, and the
  # image's first-run initdb only listens on the unix socket until it has restarted.
  if ! $DRY; then
    waited=0
    until pg_up; do
      [ "$waited" -ge "$PG_TIMEOUT" ] \
        && die "Postgres did not accept connections on :$PG_PORT within ${PG_TIMEOUT}s (docker compose logs postgres)."
      sleep 1; waited=$((waited + 1))
    done
    log "Postgres: accepting connections"
  fi
fi

# ── 2. Backend: reuse a healthy one (running this twice is fine), else boot the real WebApp. ───
if healthy; then
  log "Backend: already healthy on http://localhost:$PORT — reusing it"
  $SCRIPTED && log "  (note: --scripted-dice only applies to a backend this script starts)"
else
  mkdir -p "$OUT_DIR"
  log "Backend: starting the WebApp on http://localhost:$PORT (log: test-results/local/backend.log)"
  # Same env as the CI device gate's 'Boot the backend' step (mobile-device-uitest.yml).
  BACKEND_ENV=(ASPNETCORE_ENVIRONMENT=Development "ASPNETCORE_URLS=http://0.0.0.0:$PORT"
               "ConnectionStrings__Identity=$PG" Auth__RequireAuthorization=false)
  $SCRIPTED && BACKEND_ENV+=(Dice__Scripted=true)
  # Build first, in the foreground with its output visible: a cold WebApp + WASM build can outlast
  # any readiness timeout, so the clock below only covers startup.
  run "$DOTNET" build src/WebApp/WebApp.csproj -v q --nologo ${EXTRA[@]+"${EXTRA[@]}"}
  if $DRY; then
    run env "${BACKEND_ENV[@]}" "$DOTNET" run --project src/WebApp/WebApp.csproj --no-launch-profile --no-build
  else
    env "${BACKEND_ENV[@]}" "$DOTNET" run --project src/WebApp/WebApp.csproj --no-launch-profile --no-build \
      > "$OUT_DIR/backend.log" 2>&1 &
    BACKEND_PID=$!
    waited=0
    until healthy; do
      if ! kill -0 "$BACKEND_PID" 2>/dev/null; then
        BACKEND_PID=""; tail -n 30 "$OUT_DIR/backend.log" >&2 || true
        die "the backend exited before it became ready (full log: test-results/local/backend.log)."
      fi
      [ "$waited" -ge "$READY_TIMEOUT" ] && { tail -n 30 "$OUT_DIR/backend.log" >&2 || true
        die "the backend was not ready after ${READY_TIMEOUT}s (full log: test-results/local/backend.log)."; }
      sleep 2; waited=$((waited + 2))
    done
    log "Backend: ready"
  fi
fi

# ── 3. The app on the pinned device. ─────────────────────────────────────────────────────────
case "$TARGET" in
  web)
    log "Web: open http://localhost:$PORT — the WASM client is served by the same host."
    ;;
  android)
    log "Android: device $DEVICE → backend $DEVICE_URL"
    $REVERSE && run "$ADB" -s "$DEVICE" reverse "tcp:$PORT" "tcp:$PORT"
    # -t:Run builds, installs and launches; AdbTarget pins the device so a second booted one is never used.
    run "$DOTNET" build "$SHELL_CSPROJ" -t:Run -f net10.0-android -c "$CONFIGURATION" \
      "-p:AdbTarget=-s $DEVICE" "-p:HotDiceBackendUrl=$DEVICE_URL" ${EXTRA[@]+"${EXTRA[@]}"}
    log "Artifacts: src/HotDice.Shell/bin/$CONFIGURATION/net10.0-android/ (the .apk)"
    ;;
  ios)
    log "iOS: simulator $DEVICE → backend $DEVICE_URL"
    run "$DOTNET" build "$SHELL_CSPROJ" -t:Run -f net10.0-ios -c "$CONFIGURATION" \
      "-p:RuntimeIdentifier=$RID" "-p:_DeviceName=:v2:udid=$DEVICE" "-p:HotDiceBackendUrl=$DEVICE_URL" \
      ${EXTRA[@]+"${EXTRA[@]}"}
    log "Artifacts: src/HotDice.Shell/bin/$CONFIGURATION/net10.0-ios/$RID/ (the .app)"
    ;;
esac

$DRY && exit 0
if [ -n "$BACKEND_PID" ]; then
  log "Running. Ctrl-C stops the backend this script started."
  wait "$BACKEND_PID" || true
  BACKEND_PID=""
fi
