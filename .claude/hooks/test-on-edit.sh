#!/usr/bin/env bash
# Stop hook — test-on-edit (#342). At the end of every agent turn, run the FAST test projects that
# the working tree's uncommitted changes can affect, and feed a red result back to the agent.
#
#   * Nothing relevant changed (no .cs/.razor/.csproj/build-props change under a project the fast
#     tier depends on)  → silent exit 0, no dotnet call. This is the common case and costs ~50 ms.
#   * Tree unchanged since the last run already reported (green or red) → silent exit 0, no re-run.
#   * Tests/compile red → exit 2; stderr (a trimmed summary, not the build log) goes to the agent.
#   * Things the agent cannot fix from its change — no SDK, a NuGet restore/audit failure, a
#     timeout — never block: exit 0 with a one-line `systemMessage` warning for the human.
#
# Loop guards: a red result is reported once per tree state (an unchanged tree never re-blocks); a
# failure identical to the one just reported is not re-blocked; and while Claude is already
# continuing because of this hook (`stop_hook_active`) it blocks at most MAX_BLOCKS times in a row.
#
# Which projects: every test project under tests/ except the slow/environmental tiers
# (WebTests = Docker, E2eTests = browser, DeviceTests = emulator/device), selected when it — or any
# project it references transitively — owns a changed file. Device/emulator tests never run here.
#
# Knobs (env): HOTDICE_TEST_ON_EDIT=0 disables; HOTDICE_TEST_ON_EDIT_ARGS extra `dotnet test` args
# (e.g. "-p:NuGetAudit=false"); HOTDICE_TEST_ON_EDIT_EXCLUDE overrides the excluded project names;
# HOTDICE_TEST_ON_EDIT_MAX_BLOCKS (default 2); HOTDICE_TEST_ON_EDIT_TIMEOUT seconds (default 480);
# HOTDICE_DOTNET overrides the dotnet binary (the shell tests use a stub).
#
# Debug: `test-on-edit.sh --affected [file…]` prints the test projects the given repo-relative
# files (default: the uncommitted ones) would run, and exits.
#
# Tests: bash tests/scripts/test-on-edit.test.sh
set -uo pipefail

[ "${HOTDICE_TEST_ON_EDIT:-1}" = "0" ] && exit 0

MAX_BLOCKS="${HOTDICE_TEST_ON_EDIT_MAX_BLOCKS:-2}"
TIMEOUT_S="${HOTDICE_TEST_ON_EDIT_TIMEOUT:-480}"
EXCLUDE="${HOTDICE_TEST_ON_EDIT_EXCLUDE:-HotDice.WebTests HotDice.E2eTests HotDice.DeviceTests}"
DOTNET="${HOTDICE_DOTNET:-dotnet}"

# ── Hook input (absent when run by hand). Parsed without jq so it works on a bare macOS too. ────
INPUT=""
if [ "${1:-}" != "--affected" ] && [ ! -t 0 ]; then INPUT="$(cat 2>/dev/null || true)"; fi
STOP_ACTIVE=false
printf '%s' "$INPUT" | grep -Eq '"stop_hook_active"[[:space:]]*:[[:space:]]*true' && STOP_ACTIVE=true

# warn <message> — non-blocking note for the human (systemMessage), never seen as a failure.
warn() {
  local msg="${1//\\/\\\\}"; msg="${msg//\"/\\\"}"
  printf '{"systemMessage": "test-on-edit: %s"}\n' "$msg"
  exit 0
}

# ── Repo root: works from any subdirectory; a non-repo is a silent no-op. ──────────────────────
ROOT="$(git -C "${CLAUDE_PROJECT_DIR:-$PWD}" rev-parse --show-toplevel 2>/dev/null)" || exit 0
cd "$ROOT" || exit 0
STATE_DIR="$(git rev-parse --git-path hotdice-test-on-edit 2>/dev/null)" || exit 0
mkdir -p "$STATE_DIR" 2>/dev/null || exit 0
STATE_DIR="$(cd "$STATE_DIR" && pwd)"

# ── Changed files: staged + unstaged + untracked + deleted (both sides of a rename). ────────────
changed_files() {
  git status --porcelain=v1 -z --untracked-files=all 2>/dev/null | {
    local rename_next=false entry
    while IFS= read -r -d '' entry; do
      if $rename_next; then printf '%s\n' "$entry"; rename_next=false; continue; fi
      printf '%s\n' "${entry:3}"
      case "${entry:0:2}" in R*|C*|?R|?C) rename_next=true ;; esac
    done
  }
}

# Is this path something a build/test can observe?
relevant() {
  case "$1" in
    *.cs|*.razor|*.cshtml|*.csproj|*.props|*.targets|global.json|*.runsettings|*/appsettings*.json) return 0 ;;
    *) return 1 ;;
  esac
}
# Repo-wide build inputs: a change here can affect every project.
global_input() {
  case "$1" in
    Directory.Build.props|Directory.Build.targets|Directory.Packages.props|global.json|NuGet.config|nuget.config) return 0 ;;
    *) return 1 ;;
  esac
}

# owning_project <repo-relative path> — nearest ancestor dir holding a .csproj (repo-relative).
owning_project() {
  local dir; dir="$(dirname "$1")"
  while [ "$dir" != "." ] && [ "$dir" != "/" ]; do
    local p; p="$(ls "$dir"/*.csproj 2>/dev/null | head -n1)"
    [ -n "$p" ] && { printf '%s\n' "$p"; return 0; }
    dir="$(dirname "$dir")"
  done
  return 1
}

# direct_refs <repo-relative csproj> — repo-relative paths of its ProjectReferences.
direct_refs() {
  local proj="$1" base; base="$(dirname "$proj")"
  grep -o '<ProjectReference[^>]*Include="[^"]*"' "$proj" 2>/dev/null \
    | sed 's/.*Include="\([^"]*\)"/\1/' | tr '\\' '/' | while IFS= read -r rel; do
      local d; d="$(cd "$base/$(dirname "$rel")" 2>/dev/null && pwd)" || continue
      printf '%s\n' "${d#"$ROOT"/}/$(basename "$rel")"
    done
}

# closure <csproj> — the project plus everything it references, transitively.
closure() {
  local -a queue=("$1"); local seen=" $1 " cur ref
  while [ ${#queue[@]} -gt 0 ]; do
    cur="${queue[0]}"; queue=("${queue[@]:1}")
    printf '%s\n' "$cur"
    while IFS= read -r ref; do
      [ -n "$ref" ] || continue
      case "$seen" in *" $ref "*) continue ;; esac
      seen="$seen$ref "; queue+=("$ref")
    done < <(direct_refs "$cur")
  done
}

fast_test_projects() {
  local p name
  for p in tests/*/*.csproj; do
    [ -f "$p" ] || continue
    name="$(basename "$p" .csproj)"
    case " $EXCLUDE " in *" $name "*) continue ;; esac
    printf '%s\n' "$p"
  done
}

# affected <files…> — the fast test projects those files can affect, one per line.
affected() {
  local f all=false owners=" " o
  for f in "$@"; do
    relevant "$f" || continue
    if global_input "$f"; then all=true; continue; fi
    o="$(owning_project "$f")" && owners="$owners$o "
  done
  [ "$owners" = " " ] && ! $all && return 0
  local t c
  while IFS= read -r t; do
    if $all; then printf '%s\n' "$t"; continue; fi
    while IFS= read -r c; do
      case "$owners" in *" $c "*) printf '%s\n' "$t"; break ;; esac
    done < <(closure "$t")
  done < <(fast_test_projects)
}

# read_lines <array-name> — stdin lines into an array (mapfile is bash 4+; macOS ships bash 3.2).
read_lines() {
  local __line; eval "$1=()"
  while IFS= read -r __line; do eval "$1+=(\"\$__line\")"; done
}

if [ "${1:-}" = "--affected" ]; then
  shift
  if [ $# -gt 0 ]; then affected "$@"; else read_lines _f < <(changed_files); affected ${_f[@]+"${_f[@]}"}; fi
  exit 0
fi

read_lines FILES < <(changed_files)
read_lines PROJECTS < <(affected ${FILES[@]+"${FILES[@]}"})
[ ${#PROJECTS[@]} -gt 0 ] || exit 0   # nothing the fast tier can observe changed — the fast path

# ── Tree fingerprint over the relevant changes: an unchanged tree is never re-run or re-blocked. ──
fingerprint() {
  local f
  { printf '%s\n' "${PROJECTS[@]}"
    for f in "${FILES[@]}"; do
      relevant "$f" || continue
      printf '%s\n' "$f"
      if [ -f "$f" ]; then git hash-object -- "$f" 2>/dev/null; else echo deleted; fi
    done
  } | git hash-object --stdin
}
TREE="$(fingerprint)"
LAST_TREE="$(cat "$STATE_DIR/last-tree" 2>/dev/null || true)"
[ "$TREE" = "$LAST_TREE" ] && exit 0

# One run at a time per worktree; a concurrent turn just skips rather than queueing behind it.
LOCK="$STATE_DIR/lock"
if ! mkdir "$LOCK" 2>/dev/null; then
  # A lock older than the timeout is a crashed run — reclaim it.
  if [ -n "$(find "$LOCK" -maxdepth 0 -mmin +$(( TIMEOUT_S / 60 + 2 )) 2>/dev/null)" ]; then
    rmdir "$LOCK" 2>/dev/null; mkdir "$LOCK" 2>/dev/null || exit 0
  else
    exit 0
  fi
fi
trap 'rmdir "$LOCK" 2>/dev/null' EXIT

if ! command -v "$DOTNET" >/dev/null 2>&1; then
  echo "$TREE" > "$STATE_DIR/last-tree"
  warn "skipped — the .NET SDK is not on PATH, so the fast tests for your change were not run (see docs/remote-sessions.md)."
fi

# ── Run the affected fast projects, one after another (parallel builds collide on shared obj/). ──
LOG="$STATE_DIR/last-run.log"; : > "$LOG"
names="$(for p in "${PROJECTS[@]}"; do basename "$p" .csproj; done | paste -sd, - | sed 's/,/, /g')"
TIMER=(); command -v timeout >/dev/null 2>&1 && TIMER=(timeout "$TIMEOUT_S")
EXTRA=(); [ -n "${HOTDICE_TEST_ON_EDIT_ARGS:-}" ] && read -r -a EXTRA <<< "$HOTDICE_TEST_ON_EDIT_ARGS"
status=0
for p in "${PROJECTS[@]}"; do
  echo "=== dotnet test $p" >> "$LOG"
  ${TIMER[@]+"${TIMER[@]}"} "$DOTNET" test "$p" --nologo ${EXTRA[@]+"${EXTRA[@]}"} >> "$LOG" 2>&1
  rc=$?
  if [ $rc -eq 124 ]; then status=124; break; fi
  [ $rc -ne 0 ] && status=1
done

if [ $status -eq 0 ]; then
  echo "$TREE" > "$STATE_DIR/last-tree"; rm -f "$STATE_DIR/blocks" "$STATE_DIR/last-failure"
  warn "fast tests green for your uncommitted changes ($names)."
fi
if [ $status -eq 124 ]; then
  echo "$TREE" > "$STATE_DIR/last-tree"
  warn "fast tests timed out after ${TIMEOUT_S}s ($names) — not blocking; run them yourself. Log: $LOG"
fi

# ── Classify the failure. Restore/audit errors are environmental: warn, don't block. ────────────
compile_errors="$(grep -E ': error (CS|RZ|BL|MSB|NETSDK)[0-9]+' "$LOG" | sed -E 's/ \[[^]]*\]$//' | sort -u | head -n 25)"
restore_errors="$(grep -E ': error NU[0-9]+' "$LOG" | sed -E 's/ \[[^]]*\]$//' | sort -u)"
if [ -z "$compile_errors" ] && [ -n "$restore_errors" ]; then
  echo "$TREE" > "$STATE_DIR/last-tree"
  first="$(printf '%s\n' "$restore_errors" | head -n1 | sed -E 's/^.*: error (NU[0-9]+): /\1 /' | cut -c1-160)"
  warn "not run — NuGet restore failed ($(printf '%s\n' "$restore_errors" | wc -l | tr -d ' ') errors, e.g. $first). That is the environment, not your change; set HOTDICE_TEST_ON_EDIT_ARGS=-p:NuGetAudit=false to test locally. Log: $LOG"
fi

if [ -n "$compile_errors" ]; then
  kind="the build is broken"
  summary="$compile_errors"
else
  kind="tests failed"
  # VSTest console: "  Failed <Name> [12 ms]" then "  Error Message:" and its lines up to the stack.
  summary="$(awk '
    /^[[:space:]]*Failed [^!]/ { print; grab=1; n=0; next }
    grab && /Stack Trace:/ { grab=0; next }
    grab && n < 6 { print; n++ }
    /^(Failed!|Passed!) +- / { print }
  ' "$LOG" | head -n 60)"
  [ -n "$summary" ] || summary="$(tail -n 40 "$LOG")"
fi

# ── Loop guards. ────────────────────────────────────────────────────────────────────────────
echo "$TREE" > "$STATE_DIR/last-tree"
fail_id="$(printf '%s' "$summary" | sed -E 's/\[[0-9.]+ m?s\]//g; s/Duration: [^ ]+//g' | git hash-object --stdin)"
blocks=0
$STOP_ACTIVE && blocks="$(cat "$STATE_DIR/blocks" 2>/dev/null || echo 0)"
if $STOP_ACTIVE && [ "$fail_id" = "$(cat "$STATE_DIR/last-failure" 2>/dev/null)" ]; then
  warn "fast tests still red with the same failure after a fix attempt ($names) — not blocking again. Log: $LOG"
fi
if [ "$blocks" -ge "$MAX_BLOCKS" ]; then
  warn "fast tests still red after $blocks fix attempts ($names) — not blocking again. Log: $LOG"
fi
echo $(( blocks + 1 )) > "$STATE_DIR/blocks"
echo "$fail_id" > "$STATE_DIR/last-failure"

# stdout is non-empty on purpose: Claude Code treats a blank-stdout exit 2 whose stderr mentions
# "No such file" as non-blocking, and compiler output can contain exactly that phrase.
echo "test-on-edit: blocking — $kind"
{
  echo "test-on-edit: $kind for your uncommitted changes ($names)."
  echo
  printf '%s\n' "$summary"
  echo
  echo "Full log: $LOG"
  echo "Fix these before finishing. If they are not caused by your change (pre-existing or environmental), say so to the user instead of retrying — this hook will not block again on the same tree or the same failure."
} >&2
exit 2
