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
# Environmental failures are judged per project: a restore error in one project never hides a red
# test in another. One deadline (HOTDICE_TEST_ON_EDIT_TIMEOUT) covers the whole run.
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
# HotDice.LoadTests is the NBomber console runner (#423), not a test project; its unit tests run.
EXCLUDE="${HOTDICE_TEST_ON_EDIT_EXCLUDE:-HotDice.WebTests HotDice.E2eTests HotDice.DeviceTests HotDice.LoadTests}"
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
    NuGet.config|nuget.config) return 0 ;;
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
  { printf '%s\n' "${PROJECTS[@]}" "args:${HOTDICE_TEST_ON_EDIT_ARGS:-}" "exclude:$EXCLUDE"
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

# One run at a time per worktree; a concurrent turn just skips rather than queueing behind it. The
# lock records its owner's pid, so a run that was killed (e.g. by the hook timeout) never wedges it.
LOCK="$STATE_DIR/lock"
if ! mkdir "$LOCK" 2>/dev/null; then
  owner="$(cat "$LOCK/pid" 2>/dev/null || true)"
  if [ -n "$owner" ] && kill -0 "$owner" 2>/dev/null; then exit 0; fi
  rm -rf "$LOCK"; mkdir "$LOCK" 2>/dev/null || exit 0
fi
echo $$ > "$LOCK/pid"
CHILD=""
# kill_tree <pid> — the process and all its descendants (dotnet test → testhost, build nodes).
kill_tree() { local c; for c in $(pgrep -P "$1" 2>/dev/null); do kill_tree "$c"; done; kill -TERM "$1" 2>/dev/null; }
trap '[ -n "$CHILD" ] && kill_tree "$CHILD"; rm -rf "$LOCK"' EXIT
trap 'exit 143' TERM INT

if ! command -v "$DOTNET" >/dev/null 2>&1; then
  echo "$TREE" > "$STATE_DIR/last-tree"
  warn "skipped — the .NET SDK is not on PATH, so the fast tests for your change were not run (see docs/remote-sessions.md)."
fi

# ── Run the affected fast projects one after another (parallel builds collide on shared obj/),
#    under ONE deadline for the whole run — kept below the hook timeout in .claude/settings.json so
#    the hook always gets to report. Implemented here rather than with timeout(1), which macOS lacks.
LOG="$STATE_DIR/last-run.log"; : > "$LOG"
rm -f "$STATE_DIR"/project-*.log
names="$(for p in "${PROJECTS[@]}"; do basename "$p" .csproj; done | paste -sd, - | sed 's/,/, /g')"
EXTRA=(); [ -n "${HOTDICE_TEST_ON_EDIT_ARGS:-}" ] && read -r -a EXTRA <<< "$HOTDICE_TEST_ON_EDIT_ARGS"
DEADLINE=$(( $(date +%s) + TIMEOUT_S ))

# run_one <project> <log> — its exit code, or 124 when the deadline passed (the tree is killed).
run_one() {
  "$DOTNET" test "$1" --nologo ${EXTRA[@]+"${EXTRA[@]}"} > "$2" 2>&1 &
  CHILD=$!
  while kill -0 "$CHILD" 2>/dev/null; do
    if [ "$(date +%s)" -ge "$DEADLINE" ]; then
      kill_tree "$CHILD"; wait "$CHILD" 2>/dev/null; CHILD=""; return 124
    fi
    sleep 0.5
  done
  wait "$CHILD"; local rc=$?; CHILD=""; return $rc
}

# Per-project verdicts: pass | broken (compile) | red (tests) | env (restore/SDK — not the change).
ENV_RE=': error (NU[0-9]+|NETSDK[0-9]+|MSB4236)|compatible \.NET SDK was not found|global\.json file:'
COMPILE_RE=': error (CS|RZ|BL|MSB)[0-9]+'
# A VSTest failure ends in its duration ("  Failed Ns.Test(x: 1) [12 ms]"); NuGet's
# "  Failed to restore … (in 70 ms)." does not, and must not read as a red test.
TESTFAIL_RE='^[[:space:]]*Failed .*\[[0-9][^]]*\][[:space:]]*$'
broken=""; red=""; env_errors=""; timed_out=false; i=0
for p in "${PROJECTS[@]}"; do
  i=$((i + 1)); plog="$STATE_DIR/project-$i.log"
  run_one "$p" "$plog"; rc=$?
  { echo "=== dotnet test $p (exit $rc)"; cat "$plog"; } >> "$LOG"
  [ $rc -eq 124 ] && { timed_out=true; break; }
  [ $rc -eq 0 ] && continue
  compile="$(grep -E "$COMPILE_RE" "$plog" | grep -Ev "$ENV_RE" || true)"
  if [ -n "$compile" ]; then broken="$broken$compile"$'\n'
  elif grep -Eq "$TESTFAIL_RE|^Failed! +- " "$plog"; then red="$red$plog"$'\n'
  elif grep -Eq "$ENV_RE" "$plog"; then env_errors="$env_errors=== $p"$'\n'"$(grep -E "$ENV_RE" "$plog")"$'\n'
  else red="$red$plog"$'\n'
  fi
done

if [ -z "$broken$red" ]; then
  echo "$TREE" > "$STATE_DIR/last-tree"
  $timed_out && warn "fast tests timed out after ${TIMEOUT_S}s ($names) — not blocking; run them yourself. Log: $LOG"
  if [ -n "$env_errors" ]; then
    first="$(printf '%s' "$env_errors" | grep -v '^=== ' | head -n1 | sed -E 's/ \[[^]]*\]$//; s/^.*: error ([A-Z]+[0-9]+): /\1 /' | cut -c1-160)"
    case "$env_errors" in
      *": error NU"*) hint="set HOTDICE_TEST_ON_EDIT_ARGS=-p:NuGetAudit=false to test locally" ;;
      *) hint="install the SDK global.json asks for (docs/remote-sessions.md)" ;;
    esac
    env_projects="$(printf '%s' "$env_errors" | grep -c '^=== ' || true)"
    warn "not fully run — $env_projects of ${#PROJECTS[@]} project(s) failed in the environment before testing ($names; e.g. $first); the rest passed. That is not your change; $hint. Log: $LOG"
  fi
  rm -f "$STATE_DIR/blocks" "$STATE_DIR/last-failure"
  warn "fast tests green for your uncommitted changes ($names)."
fi

if [ -n "$broken" ]; then
  kind="the build is broken"
  summary="$(printf '%s' "$broken" | sed -E 's/ \[[^]]*\]$//' | sort -u | head -n 25)"
else
  kind="tests failed"
  summary=""
  while IFS= read -r plog; do
    [ -n "$plog" ] || continue
    # VSTest console: "  Failed <Name> [12 ms]" then "  Error Message:" and its lines up to the stack.
    part="$(awk -v re="$TESTFAIL_RE" '
      $0 ~ re { print; grab=1; n=0; next }
      grab && /Stack Trace:/ { grab=0; next }
      grab && n < 6 { print; n++ }
      /^(Failed!|Passed!) +- / { print }
    ' "$plog" | head -n 60)"
    [ -n "$part" ] || part="$(tail -n 40 "$plog")"
    summary="$summary$part"$'\n'
  done <<< "$red"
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
