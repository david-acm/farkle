#!/usr/bin/env bash
#
# Smoke tests for .github/scripts/generate-pages.sh.
# Run locally with:  bash tests/scripts/generate-pages.test.sh
#
set -uo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
GEN="$SCRIPT_DIR/.github/scripts/generate-pages.sh"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

PAGES="$WORK/pages"
mkdir -p "$PAGES"

# Pin the generator's clock. Age-based pruning compares each run's TIMESTAMP with "now"; reading
# the wall clock made every fixed 2026-05-29 fixture below "older than 90 days" once real time
# moved on, so the suite silently died in Test 1. NOW is the injected-clock seam.
export NOW=2026-05-29T13:00:00Z

fail=0
check() { # check <description> <condition-result>
  if [ "$2" = "0" ]; then
    echo "  ✓ $1"
  else
    echo "  ✗ $1"; fail=1
  fi
}

echo "Test 1: a passing run with two videos"
vids="$WORK/v1"; mkdir -p "$vids"
printf 'x' > "$vids/HappyPath.webm"
printf 'x' > "$vids/HappyPath-Bob.webm"
PAGES_DIR="$PAGES" VIDEOS_DIR="$vids" RUN_ID=1001 PR_NUMBER=42 \
  BRANCH=feature/x COMMIT_SHA=abcdef1234567 STATUS=success \
  REPO=david-acm/farkle TIMESTAMP=2026-05-29T10:00:00Z bash "$GEN" >/dev/null
[ -f "$PAGES/runs/1001/HappyPath.webm" ]; check "video copied" $?
[ -f "$PAGES/runs/1001/metadata.json" ]; check "metadata written" $?
[ -f "$PAGES/runs/1001/index.html" ]; check "per-run page written" $?
[ -f "$PAGES/index.html" ]; check "root index written" $?
[ -f "$PAGES/.nojekyll" ]; check ".nojekyll present" $?
grep -q '<video' "$PAGES/runs/1001/index.html"; check "per-run page embeds <video>" $?
grep -q 'HappyPath.webm' "$PAGES/runs/1001/metadata.json"; check "metadata lists videos" $?

echo "Test 2: a failing run with no videos still publishes"
mkdir -p "$WORK/v2"
PAGES_DIR="$PAGES" VIDEOS_DIR="$WORK/v2" RUN_ID=1002 PR_NUMBER=42 \
  STATUS=failure REPO=david-acm/farkle TIMESTAMP=2026-05-29T11:00:00Z bash "$GEN" >/dev/null
[ -f "$PAGES/runs/1002/index.html" ]; check "failed run page written" $?
grep -q '❌' "$PAGES/index.html"; check "root table shows failure badge" $?
# Newest first: 1002 must appear before 1001 in the root table.
[ "$(grep -n 'runs/1002/' "$PAGES/index.html" | head -1 | cut -d: -f1)" -lt \
  "$(grep -n 'runs/1001/' "$PAGES/index.html" | head -1 | cut -d: -f1)" ]
check "newest run listed first" $?

echo "Test 3: age-based pruning (>90 days)"
OLD=2026-01-29T13:00:00Z   # 120 days before the pinned NOW
PAGES_DIR="$PAGES" VIDEOS_DIR="$WORK/v2" RUN_ID=900 STATUS=success TIMESTAMP="$OLD" bash "$GEN" >/dev/null
# Re-run a fresh build to trigger pruning of the just-added old run.
PAGES_DIR="$PAGES" VIDEOS_DIR="$WORK/v2" RUN_ID=1003 STATUS=success \
  TIMESTAMP=2026-05-29T12:00:00Z bash "$GEN" >/dev/null
[ ! -d "$PAGES/runs/900" ]; check "run older than 90 days pruned" $?

echo "Test 4: count-based pruning (MAX_RUNS)"
P2="$WORK/pages2"; mkdir -p "$P2"
for r in 10 11 12; do
  PAGES_DIR="$P2" VIDEOS_DIR="$WORK/v2" RUN_ID=$r STATUS=success MAX_RUNS=2 \
    TIMESTAMP=2026-05-29T12:00:00Z bash "$GEN" >/dev/null
done
[ ! -d "$P2/runs/10" ] && [ -d "$P2/runs/11" ] && [ -d "$P2/runs/12" ]
check "only newest MAX_RUNS kept" $?

echo "Test 5: a storyboard (screenshots) run writes a separate page"
P3="$WORK/pages3"; mkdir -p "$P3"
shots="$WORK/s1"; mkdir -p "$shots"
for f in 01-landing 02-lobby 03-roll 04-drag 05-keep 06-pass; do
  for vp in mobile medium large short small; do printf 'x' > "$shots/$f-$vp.png"; done
done
PAGES_DIR="$P3" MODE=screenshots SCREENSHOTS_DIR="$shots" RUN_ID=2001 PR_NUMBER=7 \
  BRANCH=feature/s COMMIT_SHA=abcdef1234567 STATUS=success \
  REPO=david-acm/farkle TIMESTAMP=2026-05-29T10:00:00Z bash "$GEN" >/dev/null
[ -f "$P3/runs/2001/storyboard.html" ]; check "storyboard page written" $?
[ ! -f "$P3/runs/2001/index.html" ]; check "screenshots mode does not write the videos page" $?
[ -f "$P3/runs/2001/screenshots/01-landing-mobile.png" ]; check "screenshot copied" $?
grep -q '<img' "$P3/runs/2001/storyboard.html"; check "storyboard page embeds <img>" $?
grep -q '>mobile<' "$P3/runs/2001/storyboard.html"; check "storyboard groups by viewport" $?
grep -q '02-lobby-short.png' "$P3/runs/2001/storyboard.html"; check "storyboard shows the short-phone frames (#432)" $?
grep -q '01-landing-mobile.png' "$P3/runs/2001/metadata.json"; check "metadata lists screenshots" $?
grep -q 'storyboard.html' "$P3/index.html"; check "root table links to storyboard page" $?
grep -q '📸' "$P3/index.html"; check "root table shows a Storyboard column entry" $?

echo "Test 6: the two modes merge into one run without clobbering each other"
P4="$WORK/pages4"; mkdir -p "$P4"
vids2="$WORK/v6"; mkdir -p "$vids2"; printf 'x' > "$vids2/HappyPath.webm"
# Storyboard publishes first, then videos publishes into the same run.
PAGES_DIR="$P4" MODE=screenshots SCREENSHOTS_DIR="$shots" RUN_ID=3001 STATUS=success \
  TIMESTAMP=2026-05-29T10:00:00Z bash "$GEN" >/dev/null
PAGES_DIR="$P4" MODE=videos VIDEOS_DIR="$vids2" RUN_ID=3001 STATUS=success \
  TIMESTAMP=2026-05-29T10:05:00Z bash "$GEN" >/dev/null
grep -q 'HappyPath.webm' "$P4/runs/3001/metadata.json"; check "merge keeps videos" $?
grep -q '01-landing-mobile.png' "$P4/runs/3001/metadata.json"; check "merge preserves screenshots" $?
[ -f "$P4/runs/3001/index.html" ] && [ -f "$P4/runs/3001/storyboard.html" ]
check "both per-run pages exist after merge" $?
grep -q 'View storyboard screenshots' "$P4/runs/3001/index.html"; check "videos page cross-links to storyboard" $?
# Root table for the merged run links to both artifacts.
grep -q '🎬' "$P4/index.html" && grep -q '📸' "$P4/index.html"
check "root table shows both Videos and Storyboard entries" $?

echo "Test 7: a device run writes its own page with the inline video + frames"
P5="$WORK/pages5"; mkdir -p "$P5"
dev="$WORK/d1"; mkdir -p "$dev"
# A ~60 KB stand-in mp4 (the real guard rejects a blank/tiny recording) + per-state frames.
head -c 61440 /dev/zero > "$dev/happy-path.mp4"
for f in 01-launch 02-lobby 03-signalr-join 04-in-turn 05-rolled 06-set-aside 07-kept; do
  printf 'x' > "$dev/android-$f.png"
done
PAGES_DIR="$P5" MODE=device DEVICE_DIR="$dev" RUN_ID=4001 PR_NUMBER=9 \
  BRANCH=feature/d COMMIT_SHA=abcdef1234567 STATUS=success \
  REPO=david-acm/farkle TIMESTAMP=2026-05-29T10:00:00Z bash "$GEN" >/dev/null
[ -f "$P5/runs/4001/device.html" ]; check "device page written" $?
[ ! -f "$P5/runs/4001/index.html" ]; check "device mode does not write the videos page" $?
[ -f "$P5/runs/4001/device/happy-path.mp4" ]; check "device video copied" $?
[ -f "$P5/runs/4001/device/android-01-launch.png" ]; check "device frame copied" $?
grep -q '<video' "$P5/runs/4001/device.html"; check "device page embeds <video>" $?
grep -q 'device/happy-path.mp4' "$P5/runs/4001/device.html"; check "device page points <video> at the mp4" $?
grep -q '<img' "$P5/runs/4001/device.html"; check "device page embeds the frames" $?
grep -q 'happy-path.mp4' "$P5/runs/4001/metadata.json"; check "metadata lists device artifacts" $?
grep -q 'device.html' "$P5/index.html"; check "root table links to the device page" $?
grep -q '📱' "$P5/index.html"; check "root table shows a Device column entry" $?

echo "Test 8: a two-platform device run groups evidence per platform without collisions"
P6="$WORK/pages6"; mkdir -p "$P6"
dev2="$WORK/d2"; mkdir -p "$dev2/device-android-4002" "$dev2/device-ios-4002"
# Each platform's artifact is downloaded into its own directory; the wrapper prefixes every
# file (video included) with the platform so the flat runs/{id}/device/ copy cannot collide.
head -c 61440 /dev/zero > "$dev2/device-android-4002/android-happy-path.mp4"
head -c 61440 /dev/zero > "$dev2/device-ios-4002/ios-happy-path.mp4"
printf 'x' > "$dev2/device-android-4002/android-01-launch.png"
printf 'x' > "$dev2/device-ios-4002/ios-01-launch.png"
PAGES_DIR="$P6" MODE=device DEVICE_DIR="$dev2" RUN_ID=4002 PR_NUMBER=9 \
  BRANCH=feature/d COMMIT_SHA=abcdef1234567 STATUS=failure \
  DEVICE_PLATFORM_STATUS="android=success,ios=failure" \
  REPO=david-acm/farkle TIMESTAMP=2026-05-29T10:00:00Z bash "$GEN" >/dev/null
[ -f "$P6/runs/4002/device/android-happy-path.mp4" ] && [ -f "$P6/runs/4002/device/ios-happy-path.mp4" ]
check "both platforms' videos copied side by side" $?
[ -f "$P6/runs/4002/device/ios-01-launch.png" ]; check "iOS frame copied" $?
page="$P6/runs/4002/device.html"
grep -q '<h2[^>]*>Android' "$page"; check "device page has an Android section" $?
grep -q '<h2[^>]*>iOS' "$page"; check "device page has an iOS section" $?
# Each platform's media sits under its own heading: Android's video before the iOS heading,
# the iOS video after it.
ios_h="$(grep -n '<h2[^>]*>iOS' "$page" | head -1 | cut -d: -f1)"
and_v="$(grep -n 'device/android-happy-path.mp4' "$page" | head -1 | cut -d: -f1)"
ios_v="$(grep -n 'device/ios-happy-path.mp4' "$page" | head -1 | cut -d: -f1)"
[ -n "$ios_h" ] && [ -n "$and_v" ] && [ -n "$ios_v" ] && [ "$and_v" -lt "$ios_h" ] && [ "$ios_h" -lt "$ios_v" ]
check "each video sits under its own platform heading" $?
grep '<h2[^>]*>Android' "$page" | grep -q '✅'; check "Android section shows its own passing badge" $?
grep '<h2[^>]*>iOS' "$page" | grep -q '❌'; check "iOS section shows its own failing badge" $?
! grep -q 'Android emulator) UI happy path' "$page"; check "subtitle no longer claims Android-only" $?

echo "Test 9: a device run where one platform produced no evidence still names that platform"
P7="$WORK/pages7"; mkdir -p "$P7"
dev3="$WORK/d3"; mkdir -p "$dev3"
head -c 61440 /dev/zero > "$dev3/android-happy-path.mp4"
PAGES_DIR="$P7" MODE=device DEVICE_DIR="$dev3" RUN_ID=4003 STATUS=failure \
  DEVICE_PLATFORM_STATUS="android=success,ios=failure" \
  TIMESTAMP=2026-05-29T10:00:00Z bash "$GEN" >/dev/null
grep -q '<h2[^>]*>iOS' "$P7/runs/4003/device.html"; check "iOS section present with no files" $?
grep -q 'No evidence was captured for iOS' "$P7/runs/4003/device.html"; check "missing-evidence note names the platform" $?

echo "Test 10: an unknown MODE fails loudly"
if PAGES_DIR="$WORK/pagesX" RUN_ID=5001 MODE=bogus bash "$GEN" >/dev/null 2>&1; then
  check "unknown MODE rejected" 1
else
  check "unknown MODE rejected" 0
fi

if [ "$fail" -ne 0 ]; then
  echo "FAILED"; exit 1
fi
echo "All tests passed."
