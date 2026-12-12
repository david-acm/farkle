#!/usr/bin/env bash
#
# Wiring check for the reusable device workflow (#345). The post-deploy and release-channel smokes
# only run on main (after a roll / a store upload), so a typo in how they call
# mobile-device-android.yml would otherwise surface only after merge. This parses the workflows and
# checks, for every job that `uses:` a local reusable workflow:
#   * each `with:` key is a declared workflow_call input, and every required input is passed;
#   * each `needs.<that job>.outputs.<name>` used anywhere in the caller is a declared output.
# Run locally with:  bash tests/scripts/mobile-workflow-wiring.test.sh
#
set -uo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"

python3 - "$ROOT" <<'PY'
import os, re, sys
try:
    import yaml
except ImportError:
    sys.exit("PyYAML is required (pip install pyyaml)")

root = sys.argv[1]
wf_dir = os.path.join(root, ".github", "workflows")

def load(path):
    with open(path) as f:
        doc = yaml.safe_load(f)
    # PyYAML reads the bare key `on` as the boolean True.
    if True in doc and "on" not in doc:
        doc["on"] = doc.pop(True)
    return doc

failures, checked = [], 0
for name in sorted(os.listdir(wf_dir)):
    if not name.endswith((".yml", ".yaml")):
        continue
    path = os.path.join(wf_dir, name)
    caller = load(path)
    text = open(path).read()
    for job_id, job in (caller.get("jobs") or {}).items():
        uses = job.get("uses", "")
        if not uses.startswith("./.github/workflows/"):
            continue
        callee_path = os.path.join(root, uses[2:])
        if not os.path.exists(callee_path):
            failures.append(f"{name}:{job_id} uses {uses}, which does not exist"); continue
        callee = load(callee_path)
        call = (callee.get("on") or {}).get("workflow_call") or {}
        inputs = call.get("inputs") or {}
        outputs = call.get("outputs") or {}
        passed = job.get("with") or {}
        checked += 1
        for key in passed:
            if key not in inputs:
                failures.append(f"{name}:{job_id} passes '{key}', which {uses} does not declare")
        for key, spec in inputs.items():
            if (spec or {}).get("required") and key not in passed:
                failures.append(f"{name}:{job_id} omits required input '{key}' of {uses}")
        for used in set(re.findall(r"needs\.%s\.outputs\.([A-Za-z0-9_-]+)" % re.escape(job_id), text)):
            if used not in outputs:
                failures.append(f"{name} reads needs.{job_id}.outputs.{used}, which {uses} does not declare")

for f in failures:
    print(f"  ✗ {f}")
if not checked:
    print("  ✗ found no reusable-workflow calls to check"); sys.exit(1)
if failures:
    print("FAILURES above."); sys.exit(1)
print(f"  ✓ {checked} reusable-workflow calls match their callee's inputs and outputs")
PY
