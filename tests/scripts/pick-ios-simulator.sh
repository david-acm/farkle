#!/usr/bin/env bash
# Choose an iOS simulator from what is actually installed (#339).
#
# The device gate must not hard-code a simulator name or OS version: GitHub's runner images
# replace both every few weeks, and a pinned "iPhone 16 / iOS 18.5" fails the day the image drops
# it. So this picks by shape instead — a device family (or a name pattern) on the newest or oldest
# installed iOS runtime — and prints what it chose.
#
#   bash tests/scripts/pick-ios-simulator.sh [--family iphone|ipad] [--name <regex>] [--runtime newest|oldest] [--stdin]
#
# Reads `xcrun simctl list devices available -j`, or the same JSON from stdin with --stdin (how
# the tests drive it without Xcode — explicit, because a CI step's stdin is not a terminal either). Prints three lines — udid=, name=, runtime= — so a workflow can
# append them to $GITHUB_OUTPUT. Exits non-zero, listing what was available, when nothing matches.
set -euo pipefail

FAMILY="iphone"; NAME=""; RUNTIME="newest"; FROM_STDIN=0
while [ $# -gt 0 ]; do
  case "$1" in
    --family)  FAMILY="${2:?--family needs a value}"; shift 2 ;;
    --name)    NAME="${2:?--name needs a value}"; shift 2 ;;
    --runtime) RUNTIME="${2:?--runtime needs a value}"; shift 2 ;;
    --stdin)   FROM_STDIN=1; shift ;;
    *) echo "Unknown argument: $1" >&2; exit 2 ;;
  esac
done
case "$RUNTIME" in newest|oldest) ;; *) echo "--runtime must be 'newest' or 'oldest' (got '$RUNTIME')." >&2; exit 2 ;; esac
case "$FAMILY" in iphone|ipad) ;; *) echo "--family must be 'iphone' or 'ipad' (got '$FAMILY')." >&2; exit 2 ;; esac

if [ "$FROM_STDIN" -eq 1 ]; then
  JSON="$(cat)"
else
  JSON="$(xcrun simctl list devices available -j)"
fi

PICK_FAMILY="$FAMILY" PICK_NAME="$NAME" PICK_RUNTIME="$RUNTIME" PICK_JSON="$JSON" python3 -c '
import json, os, re, sys

family, name_re, order = os.environ["PICK_FAMILY"], os.environ["PICK_NAME"], os.environ["PICK_RUNTIME"]
prefix = {"iphone": "iPhone", "ipad": "iPad"}[family]
pattern = re.compile(name_re, re.IGNORECASE) if name_re else None

candidates, available = [], []
for runtime, devices in json.loads(os.environ["PICK_JSON"]).get("devices", {}).items():
    match = re.search(r"SimRuntime\.iOS-(\d+(?:-\d+)*)$", runtime)
    if not match:
        continue  # tvOS / watchOS / visionOS
    version = tuple(int(part) for part in match.group(1).split("-"))
    for device in devices:
        if not device.get("isAvailable", False):
            continue
        label = ".".join(map(str, version))
        available.append("%s (iOS %s)" % (device["name"], label))
        if not device["name"].startswith(prefix):
            continue
        if pattern and not pattern.search(device["name"]):
            continue
        candidates.append((version, device["name"], device["udid"]))

if not candidates:
    sys.stderr.write("No available %s simulator matches name=%r. Available: %s\n"
                     % (prefix, name_re or "*", ", ".join(sorted(available)) or "none"))
    sys.exit(1)

wanted = (max if order == "newest" else min)(version for version, _, _ in candidates)
version, name, udid = sorted(c for c in candidates if c[0] == wanted)[0]
print("udid=%s" % udid)
print("name=%s" % name)
print("runtime=%s" % ".".join(map(str, version)))
'
