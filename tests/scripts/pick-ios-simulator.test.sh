#!/usr/bin/env bash
#
# Tests for tests/scripts/pick-ios-simulator.sh — the simulator chooser used by the iOS device
# gate and the nightly breadth matrix (#339). Fed a canned `xcrun simctl list devices -j`
# document on stdin (--stdin), so it runs anywhere (no Xcode needed).
# Run locally with:  bash tests/scripts/pick-ios-simulator.test.sh
#
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
PICK="$ROOT/tests/scripts/pick-ios-simulator.sh"

fail=0
check() { # check <description> <condition-result>
  if [ "$2" = "0" ]; then echo "  ✓ $1"; else echo "  ✗ $1"; fail=1; fi
}

# Shaped like the xcode-27 runner image: three iOS runtimes (one of them with a single device),
# an unavailable device, and non-iOS runtimes that must never be chosen.
FIXTURE='{
  "devices": {
    "com.apple.CoreSimulator.SimRuntime.tvOS-27-2": [
      {"udid": "TV-1", "name": "Apple TV", "state": "Shutdown", "isAvailable": true}
    ],
    "com.apple.CoreSimulator.SimRuntime.iOS-27-0": [
      {"udid": "A-17",   "name": "iPhone 17",        "state": "Shutdown", "isAvailable": true},
      {"udid": "A-17E",  "name": "iPhone 17e",       "state": "Shutdown", "isAvailable": true},
      {"udid": "A-PAD",  "name": "iPad (A16)",       "state": "Shutdown", "isAvailable": true}
    ],
    "com.apple.CoreSimulator.SimRuntime.iOS-27-1": [
      {"udid": "B-DUO",  "name": "iPhone Duo",       "state": "Shutdown", "isAvailable": true}
    ],
    "com.apple.CoreSimulator.SimRuntime.iOS-27-2": [
      {"udid": "C-GONE", "name": "iPhone 16",        "state": "Shutdown", "isAvailable": false},
      {"udid": "C-18P",  "name": "iPhone 18 Pro",    "state": "Shutdown", "isAvailable": true},
      {"udid": "C-17",   "name": "iPhone 17",        "state": "Shutdown", "isAvailable": true},
      {"udid": "C-17E",  "name": "iPhone 17e",       "state": "Shutdown", "isAvailable": true},
      {"udid": "C-MINI", "name": "iPad mini (A20 Pro)", "state": "Shutdown", "isAvailable": true},
      {"udid": "C-PAD",  "name": "iPad (A16)",       "state": "Shutdown", "isAvailable": true}
    ],
    "com.apple.CoreSimulator.SimRuntime.iOS-9-3": [
      {"udid": "OLD-PAD", "name": "iPad Air 2", "state": "Shutdown", "isAvailable": false}
    ]
  }
}'

pick() { printf '%s' "$FIXTURE" | bash "$PICK" --stdin "$@"; }
field() { sed -n "s/^$1=//p"; }

echo "Test 1: defaults pick an iPhone on the newest runtime, deterministically"
out="$(pick)"
[ "$(printf '%s\n' "$out" | field udid)" = "C-17" ]; check "newest runtime, first iPhone by name" $?
[ "$(printf '%s\n' "$out" | field name)" = "iPhone 17" ]; check "reports the device name" $?
[ "$(printf '%s\n' "$out" | field runtime)" = "27.2" ]; check "reports the runtime version" $?

echo "Test 2: --runtime oldest picks the oldest runtime that has a matching device"
out="$(pick --runtime oldest)"
[ "$(printf '%s\n' "$out" | field udid)" = "A-17" ]; check "oldest runtime iPhone" $?
[ "$(printf '%s\n' "$out" | field runtime)" = "27.0" ]; check "runtime is 27.0" $?

echo "Test 3: --family ipad picks a tablet"
out="$(pick --family ipad)"
[ "$(printf '%s\n' "$out" | field udid)" = "C-PAD" ]; check "newest runtime iPad, first by name" $?

echo "Test 4: --name narrows by a case-insensitive regex"
out="$(pick --name 'iphone [0-9]+e$')"
[ "$(printf '%s\n' "$out" | field udid)" = "C-17E" ]; check "low-end 'e' model on the newest runtime" $?

echo "Test 5: runtimes compare numerically, not as text (9.3 is older than 27.0)"
out="$(printf '%s' "$FIXTURE" | sed 's/"udid": "OLD-PAD", "name": "iPad Air 2", "state": "Shutdown", "isAvailable": false/"udid": "OLD-PAD", "name": "iPad Air 2", "state": "Shutdown", "isAvailable": true/' \
  | bash "$PICK" --stdin --family ipad --runtime oldest)"
[ "$(printf '%s\n' "$out" | field udid)" = "OLD-PAD" ]; check "9.3 sorts below 27.x" $?

echo "Test 6: unavailable devices are never chosen"
out="$(pick --name '^iPhone 16$' 2>/dev/null)"; rc=$?
[ "$rc" -ne 0 ]; check "no available match → non-zero exit" $?
[ -z "$out" ]; check "no available match → nothing on stdout" $?

echo "Test 7: a miss explains what was available"
err="$(pick --name 'Pixel' 2>&1 >/dev/null)"
printf '%s' "$err" | grep -q 'iPhone 17'; check "error lists the available simulators" $?

echo "Test 8: a bad --runtime value is rejected"
pick --runtime middle >/dev/null 2>&1; [ $? -ne 0 ]; check "unknown --runtime rejected" $?

if [ "$fail" -ne 0 ]; then echo "FAILED"; exit 1; fi
echo "All pick-ios-simulator tests passed."
