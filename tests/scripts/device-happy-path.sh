#!/usr/bin/env bash
# Reproduce the on-device happy path (#339, ADR 0011) against a booted simulator/emulator, with
# the SAME artifacts CI produces: per-state screenshots + a video, in a diagnostics dir. One
# command, driven entirely by UITEST_* env vars so local and CI runs are identical.
#
#   Android:  UITEST_PLATFORM=android  bash tests/scripts/device-happy-path.sh
#   iOS:      UITEST_PLATFORM=ios      bash tests/scripts/device-happy-path.sh
#
# Prereqs (see docs/mobile-device-testing.md): a booted emulator/simulator, an Appium server
# (auto-started here if UITEST_APPIUM_URL is unset and `appium` is on PATH), the maui workload,
# and a backend on this machine (UITEST_BACKEND_URL, default http://localhost:5000/). The capture gotchas this script encodes — UDID
# pinning, SIGINT (not kill) to finalize the recording, class isolation — are the reference app's
# hard-won lessons; the runbook explains each.
set -euo pipefail

PLATFORM="${UITEST_PLATFORM:-android}"
# Which device test to drive (#416): `happy-path` (default) or `webview-update` — a device whose
# System WebView is below the supported floor must show the "please update" page instead.
SCENARIO="${UITEST_SCENARIO:-happy-path}"
case "$SCENARIO" in
  happy-path)     TEST_CLASS=DeviceHappyPathShould;      TEST_NAME=DriveTheOpeningFlowOnDevice; MIN_VIDEO_BYTES=51200 ;;
  # One static native page: its recording compresses far smaller than the moving happy path.
  webview-update) TEST_CLASS=WebViewUpdateRequiredShould; TEST_NAME=ShowTheUpdateMessageInsteadOfStartingBlazor; MIN_VIDEO_BYTES=10240 ;;
  *) echo "UITEST_SCENARIO must be happy-path or webview-update (got '$SCENARIO')." >&2; exit 1 ;;
esac
export UITEST_SCENARIO="$SCENARIO"
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
DIAG_DIR="${UITEST_DIAG_DIR:-$REPO_ROOT/test-results/device/$PLATFORM}"
SHELL_CSPROJ="$REPO_ROOT/src/HotDice.Shell/HotDice.Shell.csproj"
TEST_CSPROJ="$REPO_ROOT/tests/HotDice.DeviceTests/HotDice.DeviceTests.csproj"
CONFIGURATION="${UITEST_CONFIGURATION:-Release}"

rm -rf "$DIAG_DIR"; mkdir -p "$DIAG_DIR"
# Absolutise: the .NET test host resolves a RELATIVE UITEST_DIAG_DIR against its own working
# directory (the test bin dir), not this script's, so a relative path made the test write its
# screenshots/breadcrumbs somewhere that was never uploaded. An absolute path makes the wrapper and
# the test agree on one directory.
DIAG_DIR="$(cd "$DIAG_DIR" && pwd)"
export UITEST_PLATFORM UITEST_DIAG_DIR="$DIAG_DIR"

log() { printf '\n\033[1;36m[device-happy-path]\033[0m %s\n' "$*"; }

# ── Resolve the target device UDID (pinning is load-bearing — an unpinned run can attach to or
#    record the WRONG device when several are booted). ─────────────────────────────────────────
resolve_udid() {
  if [ -n "${UITEST_UDID:-}" ]; then echo "$UITEST_UDID"; return; fi
  if [ "$PLATFORM" = "android" ]; then
    adb devices | awk 'NR>1 && $2=="device" {print $1; exit}'
  else
    xcrun simctl list devices booted -j | python3 -c \
      'import json,sys; d=json.load(sys.stdin)["devices"]; print(next((x["udid"] for v in d.values() for x in v if x.get("state")=="Booted"), ""))'
  fi
}

UDID="$(resolve_udid)"
[ -n "$UDID" ] || { echo "No booted $PLATFORM device found. Boot one first (see the runbook)." >&2; exit 1; }
export UITEST_UDID="$UDID"
# Hand the test the resolved absolute adb path — a bare "adb" isn't reliably on the .NET test
# process's PATH, so its device-level screenshots need the explicit binary.
export UITEST_ADB="$(command -v adb || echo adb)"
log "Target device: $UDID"

# ── Two addresses for ONE backend. The test process runs on this machine and reaches the backend
#    on localhost (it plays the "second player"). The app reaches the same backend from inside the
#    device: the Android emulator needs the host-loopback alias 10.0.2.2, an iOS simulator shares
#    the host network. The app's address has to be baked in at build time — a device can't read a
#    host environment variable. ─────────────────────────────────────────────────────────────────
export UITEST_BACKEND_URL="${UITEST_BACKEND_URL:-http://localhost:5000/}"
if [ "$PLATFORM" = "android" ]; then
  APP_BACKEND_URL="${UITEST_APP_BACKEND_URL:-http://10.0.2.2:5000}"
else
  APP_BACKEND_URL="${UITEST_APP_BACKEND_URL:-http://localhost:5000}"
fi

# ── Build the app if a prebuilt artifact wasn't supplied. ──────────────────────────────────────
if [ -z "${UITEST_APP_PATH:-}" ]; then
  if [ "$PLATFORM" = "android" ]; then
    log "Publishing the Android app (backend: $APP_BACKEND_URL)…"
    dotnet publish "$SHELL_CSPROJ" -f net10.0-android -c "$CONFIGURATION" -p:AndroidPackageFormat=apk \
      -p:HotDiceBackendUrl="$APP_BACKEND_URL"
    UITEST_APP_PATH="$(find "$REPO_ROOT/src/HotDice.Shell/bin" -name '*-Signed.apk' -print -quit)"
    [ -n "$UITEST_APP_PATH" ] || UITEST_APP_PATH="$(find "$REPO_ROOT/src/HotDice.Shell/bin" -name '*.apk' -print -quit)"
  else
    log "Building the iOS app for the simulator (backend: $APP_BACKEND_URL)…"
    # HotDiceDeviceTest makes the WKWebView inspectable (Appium can't attach otherwise) and allows
    # cleartext http to local addresses — see the switch in HotDice.Shell.csproj.
    dotnet build "$SHELL_CSPROJ" -f net10.0-ios -c "$CONFIGURATION" -p:RuntimeIdentifier=iossimulator-arm64 \
      -p:UseInterpreter=true -p:MtouchLink=None \
      -p:HotDiceBackendUrl="$APP_BACKEND_URL" -p:HotDiceDeviceTest=true
    UITEST_APP_PATH="$(find "$REPO_ROOT/src/HotDice.Shell/bin" -name '*.app' -type d | head -n 1 || true)"
  fi
fi
[ -n "$UITEST_APP_PATH" ] || { echo "Could not locate a built app artifact." >&2; exit 1; }
[ -e "$UITEST_APP_PATH" ] || { echo "App artifact not found: $UITEST_APP_PATH" >&2; exit 1; }
# Absolutise: the Appium server resolves a relative app path against ITS working directory.
UITEST_APP_PATH="$(cd "$(dirname "$UITEST_APP_PATH")" && pwd)/$(basename "$UITEST_APP_PATH")"
export UITEST_APP_PATH
log "App artifact: $UITEST_APP_PATH"

# ── Record what we are about to drive. The WebView/OS version is the first thing to check when a
#    run looks wrong (an old System WebView renders the whole Hybrid UI dated). ─────────────────
{
  echo "platform: $PLATFORM"
  echo "udid: $UDID"
  if [ "$PLATFORM" = "android" ]; then
    echo "android: $(adb -s "$UDID" shell getprop ro.build.version.release 2>/dev/null | tr -d '\r') (API $(adb -s "$UDID" shell getprop ro.build.version.sdk 2>/dev/null | tr -d '\r'))"
    echo "model: $(adb -s "$UDID" shell getprop ro.product.model 2>/dev/null | tr -d '\r')"
    echo "screen: $(adb -s "$UDID" shell wm size 2>/dev/null | tr -d '\r')"
    echo "webview: $(adb -s "$UDID" shell dumpsys webviewupdate 2>/dev/null | grep -i 'Current WebView package' | tr -d '\r' | sed 's/^ *//')"
  else
    xcrun simctl list devices 2>/dev/null | grep -B40 "$UDID" | grep -E '^-- |'"$UDID" | tail -2 | sed 's/^ *//'
    echo "xcode: $(xcodebuild -version 2>/dev/null | tr '\n' ' ')"
  fi
} > "$DIAG_DIR/device-info.txt" 2>&1 || true
cat "$DIAG_DIR/device-info.txt"

# ── Start an Appium server if none was provided. ───────────────────────────────────────────────
APPIUM_PID=""
if [ -z "${UITEST_APPIUM_URL:-}" ]; then
  if command -v appium >/dev/null 2>&1; then
    log "Starting a local Appium server…"
    APPIUM_ARGS=(--log "$DIAG_DIR/appium.log")
    # Android only: allow on-demand Chromedriver download so the driver can automate the WebView
    # whatever the System WebView's Chromium version is (paired with the chromedriverAutodownload
    # capability). The flag names the uiautomator2 driver, which an iOS-only host doesn't have.
    [ "$PLATFORM" = "android" ] && APPIUM_ARGS+=(--allow-insecure=uiautomator2:chromedriver_autodownload)
    appium "${APPIUM_ARGS[@]}" >/dev/null 2>&1 &
    APPIUM_PID=$!
    export UITEST_APPIUM_URL="http://127.0.0.1:4723/"
    # Poll for readiness instead of sleeping a fixed time: a cold server on a busy runner can take
    # longer than any guess, and a run that starts before it listens fails for the wrong reason.
    appium_ready=0
    for _ in $(seq 1 60); do
      if curl -sf "${UITEST_APPIUM_URL}status" >/dev/null 2>&1; then appium_ready=1; break; fi
      kill -0 "$APPIUM_PID" 2>/dev/null || break
      sleep 1
    done
    if [ "$appium_ready" -ne 1 ]; then
      echo "::error::The Appium server did not become ready (see appium.log in the artifact)." >&2
      tail -40 "$DIAG_DIR/appium.log" 2>/dev/null || true
      kill "$APPIUM_PID" 2>/dev/null || true
      exit 1
    fi
  else
    echo "Appium is not on PATH and UITEST_APPIUM_URL is unset. Install appium or set the URL." >&2
    exit 1
  fi
fi

# ── Start screen recording, PINNED to the resolved UDID. Finalize with SIGINT (NOT kill) or the
#    container writes a truncated, unplayable file. ─────────────────────────────────────────────
# Every file this run writes carries the platform prefix (the per-state frames already did), so
# the Android and iOS artifacts can be published side by side without one overwriting the other.
VIDEO="$DIAG_DIR/$PLATFORM-happy-path.mp4"
REC_PID=""
LOG_PID=""
start_recording() {
  if [ "$PLATFORM" = "android" ]; then
    # screenrecord caps at 180s; the opening flow is well under that.
    adb -s "$UDID" shell screenrecord --time-limit 180 /sdcard/happy-path.mp4 &
    REC_PID=$!
  else
    xcrun simctl io "$UDID" recordVideo --codec=h264 --force "$VIDEO" &
    REC_PID=$!
  fi
}
finalize_recording() {
  [ -n "$REC_PID" ] || return 0
  # SIGINT (the gotcha) so the recorder flushes a valid file instead of truncating. On Android the
  # local `adb shell screenrecord` client won't relay the signal to the device-side recorder, so
  # signal it there too — otherwise the wait blocks until screenrecord's own 180s limit.
  if [ "$PLATFORM" = "android" ]; then
    adb -s "$UDID" shell pkill -INT screenrecord >/dev/null 2>&1 || true
  fi
  kill -INT "$REC_PID" 2>/dev/null || true
  wait "$REC_PID" 2>/dev/null || true
  REC_PID=""
  if [ "$PLATFORM" = "android" ]; then
    sleep 2
    adb -s "$UDID" pull /sdcard/happy-path.mp4 "$VIDEO" >/dev/null 2>&1 || true
    adb -s "$UDID" shell rm -f /sdcard/happy-path.mp4 >/dev/null 2>&1 || true
  fi
}
# The app's own log is what explains a launch crash or a blank WebView. iOS: stream the unified
# log for the app's process while the test runs. Android: dump logcat once at the end.
start_app_log() {
  if [ "$PLATFORM" = "ios" ]; then
    xcrun simctl spawn "$UDID" log stream --style compact \
      --predicate 'processImagePath CONTAINS "HotDice"' > "$DIAG_DIR/ios-app.log" 2>&1 &
    LOG_PID=$!
  fi
}
finalize_app_log() {
  if [ -n "$LOG_PID" ]; then
    kill "$LOG_PID" 2>/dev/null || true
    wait "$LOG_PID" 2>/dev/null || true
    LOG_PID=""
  fi
  if [ "$PLATFORM" = "android" ] && [ ! -f "$DIAG_DIR/android-logcat.txt" ]; then
    adb -s "$UDID" logcat -d -t 4000 > "$DIAG_DIR/android-logcat.txt" 2>/dev/null || true
  fi
}
cleanup() {
  finalize_recording
  finalize_app_log
  [ -n "$APPIUM_PID" ] && kill "$APPIUM_PID" 2>/dev/null || true
}
trap cleanup EXIT

log "Recording to $VIDEO"
start_recording
start_app_log

# ── Run the one UI class in isolation (a shared process can leak driver/session state). ─────────
set +e
dotnet test "$TEST_CSPROJ" -c "$CONFIGURATION" \
  --filter "FullyQualifiedName~$TEST_CLASS" \
  --logger "trx;LogFileName=device-happy-path.trx" \
  --results-directory "$DIAG_DIR" 2>&1 | tee "$DIAG_DIR/dotnet-test.log"
STATUS=${PIPESTATUS[0]}
set -e

# A SKIPPED happy path must not read as success — a skipped xUnit test exits 0, which would let an
# unconfigured/misdriven run report a false green. If the test skipped, fail loudly.
if grep -q "$TEST_NAME \[SKIP\]" "$DIAG_DIR/dotnet-test.log" 2>/dev/null; then
  echo "::error::The device test ($SCENARIO) SKIPPED — UITEST_* was not visible to the test process. Treating as failure."
  STATUS=1
fi

finalize_recording; finalize_app_log; trap - EXIT; [ -n "$APPIUM_PID" ] && kill "$APPIUM_PID" 2>/dev/null || true

# Evidence guard: a green run with no real evidence proves nothing (CLAUDE.md "evidence the change").
# The VIDEO is the primary visual proof, so a missing/blank one is FATAL — a real ~30s screen recording
# is comfortably over 50 KB, a truncated/blank one is a few KB. Per-state screenshots are supplementary
# (the video already shows the flow), so their absence is only a WARNING — with a breadcrumb left by the
# test explaining why any given frame was lost.
video_bytes="$([ -f "$VIDEO" ] && wc -c < "$VIDEO" 2>/dev/null || echo 0)"
if [ "${video_bytes:-0}" -lt "$MIN_VIDEO_BYTES" ]; then
  echo "::error::Evidence check — video missing or under $((MIN_VIDEO_BYTES / 1024)) KB (${video_bytes} bytes at $VIDEO); recording is blank or truncated."
  STATUS=1
fi
# The frames must show the screen CHANGING. A device whose display stops refreshing still passes a
# DOM-driven test, and then every frame (and the video) shows the first screen — evidence of
# nothing. Seven states cannot honestly produce fewer than three different pictures.
frame_count="$(find "$DIAG_DIR" -maxdepth 1 -name "$PLATFORM-*.png" 2>/dev/null | wc -l | tr -d ' ')"
if [ "${frame_count:-0}" -ge 5 ]; then
  distinct_frames="$(find "$DIAG_DIR" -maxdepth 1 -name "$PLATFORM-*.png" -exec cksum {} \; 2>/dev/null | awk '{print $1}' | sort -u | wc -l | tr -d ' ')"
  if [ "${distinct_frames:-0}" -lt 3 ]; then
    echo "::error::Evidence check — $frame_count per-state screenshots but only $distinct_frames distinct image(s): the device screen was not updating, so the frames and the video do not show the flow."
    STATUS=1
  fi
fi
if [ -z "$(find "$DIAG_DIR" -maxdepth 1 -name '*.png' -print -quit 2>/dev/null)" ]; then
  echo "::warning::Evidence check — no per-state screenshots (*.png) captured in $DIAG_DIR; the video is the evidence for this run (see any *.capture-error.txt breadcrumb)."
fi

log "Artifacts in $DIAG_DIR:"; ls -1 "$DIAG_DIR" || true

# On failure, put the most useful evidence in the console as well: the artifact is a download away,
# and a job log is often all a reviewer (or an agent without artifact access) can read.
if [ "$STATUS" -ne 0 ]; then
  log "Appium log (last lines, xcodebuild chatter removed):"
  grep -v -e '\[Xcode\]' -e 'ECONNREFUSED' -e "to command name 'getStatus'" -e 'Proxying \[GET /status\]' \
    "$DIAG_DIR/appium.log" 2>/dev/null | tail -n 150 | cut -c1-400 || true
  for app_log in "$DIAG_DIR/ios-app.log" "$DIAG_DIR/android-logcat.txt"; do
    [ -f "$app_log" ] || continue
    log "App log (last lines of $(basename "$app_log")):"
    tail -n 60 "$app_log" | cut -c1-400 || true
  done
  failure_dom="$(find "$DIAG_DIR" -maxdepth 1 -name '*-failure.html' -print 2>/dev/null | head -n 1 || true)"
  if [ -n "$failure_dom" ]; then
    log "WebView DOM at failure (first 3000 characters of $(basename "$failure_dom")):"
    head -c 3000 "$failure_dom" || true; echo
  fi
fi
exit $STATUS
