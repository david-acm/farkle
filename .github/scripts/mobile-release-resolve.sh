#!/usr/bin/env bash
#
# Store release (#340), step 1: decide WHICH device build to release and find its artifacts.
#
# A release may only ship what `CD - Mobile Device Builds` (mobile-build.yml) produced from a
# successful build of `main`. That workflow is also dispatchable on any branch, so a run id handed to
# the manual release is checked here, not trusted.
#
# Inputs (env):
#   REPO    required — owner/name (github.repository)
#   RUN_ID  optional — a mobile-build.yml run id; empty → the latest successful run on main
#   gh      the GitHub CLI, authenticated with GH_TOKEN (actions: read)
#
# Outputs (`key=value` on stdout, and appended to $GITHUB_OUTPUT when set):
#   run_id, head_sha, android_artifact, ios_artifact, build_version
# An artifact name is EMPTY when the run has no such artifact (e.g. the iOS build was unsigned, so no
# .ipa was uploaded) or it has expired (14-day retention) — the plan step turns that into a skip.
#
set -euo pipefail

readonly BUILD_WORKFLOW=".github/workflows/mobile-build.yml"

REPO="${REPO:?REPO is required (owner/name)}"
RUN_ID="${RUN_ID:-}"

die() { echo "::error title=Mobile release::$*" >&2; exit 1; }
emit() {
  echo "$1=$2"
  [ -n "${GITHUB_OUTPUT:-}" ] && echo "$1=$2" >> "$GITHUB_OUTPUT"
  return 0
}

if [ -z "$RUN_ID" ]; then
  RUN_ID="$(gh api "repos/$REPO/actions/workflows/$(basename "$BUILD_WORKFLOW")/runs?branch=main&status=success&per_page=1" \
    --jq '.workflow_runs[0].id // empty')"
  [ -n "$RUN_ID" ] || die "no successful '$BUILD_WORKFLOW' run on main to release"
fi
[[ "$RUN_ID" =~ ^[0-9]+$ ]] || die "run id must be numeric, got '$RUN_ID'"

run_json="$(gh api "repos/$REPO/actions/runs/$RUN_ID")"
path="$(jq -r '.path' <<<"$run_json")"
conclusion="$(jq -r '.conclusion' <<<"$run_json")"
branch="$(jq -r '.head_branch' <<<"$run_json")"
event="$(jq -r '.event' <<<"$run_json")"

[ "$path" = "$BUILD_WORKFLOW" ] || die "run $RUN_ID is '$path', not '$BUILD_WORKFLOW'"
[ "$conclusion" = "success" ] || die "run $RUN_ID concluded '$conclusion', not success"
[ "$branch" = "main" ] || die "run $RUN_ID built branch '$branch'; only main builds are released"
case "$event" in
  push|workflow_dispatch) ;;
  *) die "run $RUN_ID was triggered by '$event'; only push/workflow_dispatch builds of main are released" ;;
esac

# Live (unexpired) artifact names; at most one per platform per run.
names="$(gh api "repos/$REPO/actions/runs/$RUN_ID/artifacts?per_page=100" \
  --jq '.artifacts[] | select(.expired == false) | .name')"
android="$(grep -m1 '^hotdice-android-' <<<"$names" || true)"
ios="$(grep -m1 '^hotdice-ios-' <<<"$names" || true)"

# Both artifacts are named hotdice-<platform>-<build_version> (mobile-version.sh).
build_version="${android#hotdice-android-}"
[ -n "$android" ] || build_version="${ios#hotdice-ios-}"

emit run_id "$RUN_ID"
emit head_sha "$(jq -r '.head_sha' <<<"$run_json")"
emit android_artifact "$android"
emit ios_artifact "$ios"
emit build_version "$build_version"
