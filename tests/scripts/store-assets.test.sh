#!/usr/bin/env bash
#
# Tests for assets/manifest.json — the versioned per-store listing asset manifest (#341).
# The manifest is the contract between the repo and the store consoles: every field a console asks
# for is listed with its limit, and this script proves the committed files honour those limits
# before anyone pastes them into App Store Connect or the Play Console.
#
# Run locally with:  bash tests/scripts/store-assets.test.sh
# Needs only python3 (standard library) — no network, no store account.
#
set -uo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"

python3 - "$REPO_ROOT" <<'PY'
import json, os, re, struct, sys

root = sys.argv[1]
assets = os.path.join(root, "assets")
manifest_path = os.path.join(assets, "manifest.json")
failed = False


def check(description, ok, detail=""):
    global failed
    if ok:
        print(f"  ✓ {description}")
    else:
        failed = True
        print(f"  ✗ {description}" + (f" — {detail}" if detail else ""))


def png_info(path):
    """(width, height, has_alpha) read from the PNG header — no imaging library needed."""
    with open(path, "rb") as f:
        head = f.read(26)
    if head[:8] != b"\x89PNG\r\n\x1a\n" or head[12:16] != b"IHDR":
        return None
    width, height = struct.unpack(">II", head[16:24])
    colour_type = head[25]
    # Colour types 4 and 6 carry an alpha channel; a palette or truecolour image can still be
    # transparent through a tRNS chunk, which the stores reject just the same.
    with open(path, "rb") as f:
        has_trns = b"tRNS" in f.read()
    return width, height, colour_type in (4, 6) or has_trns


# Every field the two consoles will not let a listing be saved without (plus the ones the
# release runbooks reference). Removing one from the manifest must be a deliberate, reviewed act.
REQUIRED_IDS = [
    "play.title", "play.short-description", "play.full-description", "play.privacy-policy-url",
    "play.icon", "play.feature-graphic", "play.phone-screenshots",
    "play.tablet-7-screenshots", "play.tablet-10-screenshots",
    "appstore.name", "appstore.subtitle", "appstore.promotional-text",
    "appstore.description", "appstore.keywords", "appstore.release-notes",
    "appstore.support-url", "appstore.marketing-url", "appstore.privacy-policy-url",
    "appstore.copyright", "appstore.icon",
    "appstore.iphone-screenshots", "appstore.iphone-medium-screenshots", "appstore.ipad-screenshots",
    "legal.privacy-policy",
]
STATUSES = {"ready", "draft", "placeholder"}
KINDS = {"text", "image", "image-set"}

print("Test 1: the manifest exists and is well-formed")
try:
    with open(manifest_path, encoding="utf-8") as f:
        manifest = json.load(f)
    entries = manifest["assets"]
    check("assets/manifest.json parses and has an 'assets' list", isinstance(entries, list))
except (OSError, ValueError, KeyError) as e:
    check("assets/manifest.json parses and has an 'assets' list", False, str(e))
    sys.exit(1)

ids = [e.get("id") for e in entries]
check("asset ids are unique", len(ids) == len(set(ids)))
for e in entries:
    missing = [k for k in ("id", "store", "kind", "path", "status", "suppliedBy", "usedIn") if not e.get(k)]
    check(f"{e.get('id', '?')}: has id/store/kind/path/status/suppliedBy/usedIn", not missing, f"missing {missing}")
    check(f"{e.get('id', '?')}: status and kind are known values",
          e.get("status") in STATUSES and e.get("kind") in KINDS,
          f"status={e.get('status')} kind={e.get('kind')}")

# A malformed entry has been reported above; drop it so the remaining checks still run.
entries = [e for e in entries if all(e.get(k) for k in ("id", "store", "kind", "path", "status"))
           and e["status"] in STATUSES and e["kind"] in KINDS]

print("Test 2: every console-required asset has a manifest entry")
for required in REQUIRED_IDS:
    check(f"{required} is listed", required in ids)

print("Test 3: text assets exist, are non-empty and fit the store's character limit")
for e in (x for x in entries if x.get("kind") == "text"):
    path = os.path.join(assets, e["path"])
    if e["status"] == "placeholder":
        check(f"{e['id']}: placeholder has no file yet (flip the status when it lands)", not os.path.exists(path))
        continue
    if not os.path.isfile(path):
        check(f"{e['id']}: {e['path']} exists", False)
        continue
    with open(path, encoding="utf-8") as f:
        text = f.read().rstrip("\n")
    check(f"{e['id']}: is not empty", len(text.strip()) > 0)
    if "maxLength" in e:
        unit = e.get("limitUnit", "characters")
        size = len(text.encode("utf-8")) if unit == "bytes" else len(text)
        check(f"{e['id']}: {size} ≤ {e['maxLength']} {unit}", size <= e["maxLength"])
    if e.get("singleLine"):
        check(f"{e['id']}: is a single line", "\n" not in text)
    if e["id"].endswith("-url"):
        check(f"{e['id']}: is an https:// URL", re.fullmatch(r"https://\S+", text) is not None)
    if e["status"] == "ready":
        # 'ready' means safe to paste into a console — an unfilled <PLACEHOLDER> is not.
        unfilled = sorted(set(re.findall(r"<[A-Z][A-Z_]*>", text)))
        check(f"{e['id']}: marked ready and has no unfilled placeholder", not unfilled, f"found {unfilled}")

print("Test 4: image assets declare exact pixel sizes; committed images match them")


def allowed_sizes(e):
    return [tuple(s) for s in e.get("sizes", [])]


def check_png(e, path, label):
    info = png_info(path)
    if info is None:
        check(f"{label}: is a PNG", False)
        return
    width, height, has_alpha = info
    sizes = allowed_sizes(e)
    check(f"{label}: {width}x{height} is an accepted size", (width, height) in sizes, f"accepted: {sizes}")
    if e.get("alpha") == "forbidden":
        check(f"{label}: has no alpha channel", not has_alpha)
    if "maxBytes" in e:
        check(f"{label}: ≤ {e['maxBytes']} bytes", os.path.getsize(path) <= e["maxBytes"])


for e in (x for x in entries if x.get("kind") in ("image", "image-set")):
    check(f"{e['id']}: declares at least one accepted width×height",
          len(allowed_sizes(e)) > 0 and all(len(s) == 2 for s in allowed_sizes(e)))
    path = os.path.join(assets, e["path"])
    if e["kind"] == "image":
        if e["status"] == "placeholder":
            check(f"{e['id']}: placeholder has no file yet (flip the status when it lands)", not os.path.exists(path))
        elif not os.path.isfile(path):
            check(f"{e['id']}: {e['path']} exists", False)
        else:
            check_png(e, path, e["id"])
    else:
        check(f"{e['id']}: declares min/max screenshot counts",
              isinstance(e.get("minCount"), int) and isinstance(e.get("maxCount"), int))
        found = sorted(os.listdir(path)) if os.path.isdir(path) else []
        shots = [n for n in found if n.lower().endswith(".png") and os.path.isfile(os.path.join(path, n))]
        strays = [n for n in found if n not in shots and n != ".gitkeep"]
        check(f"{e['id']}: the directory holds only .png screenshots", not strays, f"unexpected: {strays}")
        if e["status"] == "placeholder":
            check(f"{e['id']}: placeholder has no screenshots yet (flip the status when they land)", not shots)
        else:
            check(f"{e['id']}: {len(shots)} screenshots within {e.get('minCount')}..{e.get('maxCount')}",
                  e.get("minCount", 0) <= len(shots) <= e.get("maxCount", 0))
            for shot in shots:
                check_png(e, os.path.join(path, shot), f"{e['id']}/{shot}")

print("Test 5: no orphans — every file under assets/ is the manifest, a README, or a listed asset")
listed_files = {os.path.normpath(e["path"]) for e in entries if e.get("kind") != "image-set"}
listed_dirs = [os.path.normpath(e["path"]) for e in entries if e.get("kind") == "image-set"]
orphans = []
for dirpath, _, filenames in os.walk(assets):
    for name in filenames:
        rel = os.path.normpath(os.path.relpath(os.path.join(dirpath, name), assets))
        # Only the top-level README and the manifest are exempt by name; everything else must be listed.
        known = (rel in ("manifest.json", "README.md") or rel in listed_files
                 or any(rel.startswith(d + os.sep) for d in listed_dirs))
        if not known:
            orphans.append(rel)
check("no unlisted files under assets/", not orphans, f"unlisted: {orphans}")

print("Test 6: listing copy keeps to the naming decision (docs/app-identity.md)")
# The listing describes the genre instead of using the name 'Farkle', which is widely reported to be
# another company's trademark for dice games (not verified here — the owner's check and decision are
# recorded in docs/app-identity.md). Read that before changing this.
for e in (x for x in entries if x.get("kind") == "text" and x.get("store") in ("play", "appstore")):
    path = os.path.join(assets, e["path"])
    if os.path.isfile(path):
        with open(path, encoding="utf-8") as f:
            check(f"{e['id']}: does not use the name 'Farkle'", "farkle" not in f.read().lower())

print("Test 7: values that must agree across the two stores do")


def read_asset(asset_id):
    entry = next((e for e in entries if e["id"] == asset_id), None)
    path = os.path.join(assets, entry["path"]) if entry else ""
    if not os.path.isfile(path):
        return None
    with open(path, encoding="utf-8") as f:
        return f.read()


privacy_urls = {read_asset("play.privacy-policy-url"), read_asset("appstore.privacy-policy-url")}
check("both stores point at the same privacy-policy URL", len(privacy_urls) == 1 and None not in privacy_urls)

print("Test 8: the app identity in the manifest matches the shell project")
with open(os.path.join(root, "src", "HotDice.Shell", "HotDice.Shell.csproj"), encoding="utf-8-sig") as f:
    csproj = f.read()
app = manifest.get("app", {})
check("applicationId matches <ApplicationId>", f"<ApplicationId>{app.get('applicationId')}</ApplicationId>" in csproj)
check("displayName matches <ApplicationTitle>", f"<ApplicationTitle>{app.get('displayName')}</ApplicationTitle>" in csproj)

print()
if failed:
    print("FAILED")
    sys.exit(1)
print("All store-asset manifest checks passed")
PY
