#!/usr/bin/env bash
#
# Tests for .claude/hooks/test-on-edit.sh — the Stop hook that runs the fast test tier on
# uncommitted changes (#342). Every scenario runs against a throwaway git repo shaped like this one
# (src/ projects, tests/ projects with ProjectReferences, excluded slow tiers) and a stub `dotnet`
# that records its calls and fakes a pass, a red test, a compile error, a restore failure or a hang.
# Run locally with:  bash tests/scripts/test-on-edit.test.sh
#
set -uo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
HOOK="$REPO_ROOT/.claude/hooks/test-on-edit.sh"
WORK="$(mktemp -d)"; trap 'rm -rf "$WORK"' EXIT

fail=0
check() { # check <description> <condition-result(0=pass)>
  if [ "$2" = "0" ]; then echo "  ✓ $1"; else echo "  ✗ $1"; fail=1; fi
}

# ── The stub dotnet: logs each call; STUB_MODE picks the outcome. ─────────────────────────────
mkdir -p "$WORK/bin"
cat > "$WORK/bin/dotnet" <<'STUB'
#!/usr/bin/env bash
echo "$*" >> "$STUB_LOG"
# STUB_MODE_<Project_Name> (dots → _) overrides STUB_MODE for one test project.
mode_var="STUB_MODE_$(basename "$2" .csproj | tr . _)"; mode="${!mode_var:-${STUB_MODE:-pass}}"
case "$mode" in
  pass)    echo "Passed!  - Failed: 0, Passed: 3, Skipped: 0, Total: 3"; exit 0 ;;
  fail)    echo "Build succeeded."
           echo "  Failed ${STUB_TEST:-A.Tests.ScoreShould.CountFives} [12 ms]"
           echo "  Error Message:"
           echo "   Expected score to be 50, but found 0."
           echo "  Stack Trace:"
           echo "     at A.Tests.ScoreShould.CountFives() in /x/ScoreShould.cs:line 9"
           for i in $(seq 1 200); do echo "noise line $i"; done
           echo "Failed!  - Failed: 1, Passed: 2, Skipped: 0, Total: 3"; exit 1 ;;
  compile) for i in 1 2 3; do  # the same error repeated per target, as msbuild does
             echo "/r/src/A/X.cs(3,5): error CS0103: The name 'oops' does not exist in the current context [/r/tests/A.Tests/A.Tests.csproj]"
           done
           echo "/r/src/A/Y.cs(1,1): error CS2001: Source file '/r/src/A/Gone.cs' could not be found. No such file [/r/tests/A.Tests/A.Tests.csproj]"
           exit 1 ;;
  restore) # Real dotnet restore output, including the "  Failed to restore" lines (not test failures).
           echo "/r/src/A/A.csproj : error NU1903: Warning As Error: Package 'Some.Pkg' 1.0.0 has a known high severity vulnerability [/r/tests/A.Tests/A.Tests.csproj]"
           echo "  Failed to restore /r/src/A/A.csproj (in 70 ms)."
           echo "  Restored /r/src/B/B.csproj (in 3 ms)."
           exit 1 ;;
  hang)    echo $$ >> "$STUB_LOG.pids"; sleep "${STUB_HANG:-5}"; exit 0 ;;
  sdk)     echo "/usr/lib/dotnet/sdk/9.0.100/Microsoft.NET.TargetFrameworkInference.targets(166,5): error NETSDK1045: The current .NET SDK does not support targeting .NET 10.0. [/r/tests/A.Tests/A.Tests.csproj]"
           exit 1 ;;
  nosdk)   echo "A compatible .NET SDK was not found."; echo "Requested SDK version: 10.0.0"; echo "global.json file: /r/global.json"
           exit 145 ;;
esac
STUB
chmod +x "$WORK/bin/dotnet"

# new_repo — a fresh fixture repo in $R: B references A; WebTests/DeviceTests are slow tiers.
new_repo() {
  R="$WORK/repo$RANDOM$RANDOM"; mkdir -p "$R"
  proj() { mkdir -p "$R/$(dirname "$1")"; { echo '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>'
    shift_refs "${@:2}"; echo '</ItemGroup></Project>'; } > "$R/$1"; }
  shift_refs() { local r; for r in "$@"; do echo "  <ProjectReference Include=\"$r\" />"; done; }
  proj src/A/A.csproj
  proj src/B/B.csproj '..\A\A.csproj'
  proj src/Shell/Shell.csproj '..\B\B.csproj'
  proj tests/A.Tests/A.Tests.csproj '..\..\src\A\A.csproj'
  proj tests/B.Tests/B.Tests.csproj '..\..\src\B\B.csproj'
  proj tests/HotDice.WebTests/HotDice.WebTests.csproj '..\..\src\A\A.csproj'
  proj tests/HotDice.DeviceTests/HotDice.DeviceTests.csproj '..\..\src\Shell\Shell.csproj'
  echo 'class X {}' > "$R/src/A/X.cs"; echo 'class Y {}' > "$R/src/B/Y.cs"
  echo '# readme' > "$R/README.md"; echo '<Project/>' > "$R/Directory.Build.props"
  git -C "$R" init -q && git -C "$R" add -A \
    && git -C "$R" -c user.email=t@t -c user.name=t commit -qm init
  : > "$WORK/calls"
}

# hook [stdin-json] — run the hook in $R (env: CWD, STUB_MODE, extra exported knobs).
hook() {
  OUT="$( cd "${CWD:-$R}" && printf '%s' "${1:-{\"hook_event_name\":\"Stop\",\"stop_hook_active\":false\}}" \
    | env CLAUDE_PROJECT_DIR="${PROJECT_DIR-$R}" STUB_LOG="$WORK/calls" PATH="$WORK/bin:$PATH" \
      bash "$HOOK" 2>"$WORK/err" )"; RC=$?
  ERR="$(cat "$WORK/err")"
}
calls() { wc -l < "$WORK/calls" | tr -d ' '; }
ACTIVE='{"hook_event_name":"Stop","stop_hook_active":true}'

echo "Test 1: a clean tree is a silent no-op that never calls dotnet"
new_repo; hook
check "exits 0" "$RC"; [ -z "$OUT$ERR" ]; check "prints nothing" "$?"; [ "$(calls)" = 0 ]; check "no dotnet call" "$?"

echo "Test 2: a docs-only change is a silent no-op"
new_repo; echo more >> "$R/README.md"; hook
check "exits 0" "$RC"; [ "$(calls)" = 0 ]; check "no dotnet call" "$?"

echo "Test 3: a change in A runs A.Tests and B.Tests (transitive), never the slow tiers"
new_repo; echo '// edit' >> "$R/src/A/X.cs"; STUB_MODE=pass hook
check "exits 0 when green" "$RC"
grep -q 'tests/A.Tests/A.Tests.csproj' "$WORK/calls"; check "ran A.Tests" "$?"
grep -q 'tests/B.Tests/B.Tests.csproj' "$WORK/calls"; check "ran B.Tests (B references A)" "$?"
! grep -qE 'WebTests|DeviceTests' "$WORK/calls"; check "skipped WebTests and DeviceTests" "$?"
echo "$OUT" | grep -q '"systemMessage".*green'; check "tells the human it was green" "$?"

echo "Test 4: a change in B runs only B.Tests"
new_repo; echo '// edit' >> "$R/src/B/Y.cs"; hook
[ "$(calls)" = 1 ] && grep -q 'B.Tests' "$WORK/calls"; check "exactly one call, B.Tests" "$?"

echo "Test 5: a shell-only change (only the device tier depends on it) runs nothing"
new_repo; echo 'class S {}' > "$R/src/Shell/S.cs"; hook
check "exits 0" "$RC"; [ "$(calls)" = 0 ]; check "no dotnet call" "$?"

echo "Test 6: a red test blocks with a trimmed summary on stderr"
new_repo; echo '// edit' >> "$R/src/B/Y.cs"; STUB_MODE=fail hook
[ "$RC" = 2 ]; check "exits 2" "$?"
echo "$ERR" | grep -q 'Failed A.Tests.ScoreShould.CountFives'; check "names the failing test" "$?"
echo "$ERR" | grep -q 'Expected score to be 50'; check "includes the assertion message" "$?"
! echo "$ERR" | grep -q 'noise line'; check "omits the build/test noise" "$?"
[ -n "$OUT" ]; check "stdout non-blank (keeps exit 2 blocking)" "$?"

echo "Test 7: the same tree, run again, is not re-run and not re-blocked"
STUB_MODE=fail hook
check "exits 0" "$RC"; [ "$(calls)" = 1 ]; check "no second dotnet call" "$?"

echo "Test 8: a fix attempt that leaves the identical failure is not blocked again"
echo '// attempt' >> "$R/src/B/Y.cs"; STUB_MODE=fail hook "$ACTIVE"
check "exits 0" "$RC"; echo "$OUT" | grep -q 'same failure'; check "warns the human instead" "$?"

echo "Test 9: changing failures stop blocking after MAX_BLOCKS consecutive blocks"
new_repo; export HOTDICE_TEST_ON_EDIT_MAX_BLOCKS=2
echo '// 1' >> "$R/src/B/Y.cs"; STUB_MODE=fail STUB_TEST=T.One hook;           r1=$RC
echo '// 2' >> "$R/src/B/Y.cs"; STUB_MODE=fail STUB_TEST=T.Two hook "$ACTIVE";  r2=$RC
echo '// 3' >> "$R/src/B/Y.cs"; STUB_MODE=fail STUB_TEST=T.Three hook "$ACTIVE"; r3=$RC
[ "$r1$r2$r3" = "220" ]; check "blocks, blocks, then gives up (got $r1$r2$r3)" "$?"
echo "$OUT" | grep -q 'fix attempts'; check "says why it stopped blocking" "$?"
unset HOTDICE_TEST_ON_EDIT_MAX_BLOCKS

echo "Test 10: a fresh user turn (stop_hook_active=false) resets the block count"
echo '// 4' >> "$R/src/B/Y.cs"; STUB_MODE=fail STUB_TEST=T.Four hook
[ "$RC" = 2 ]; check "blocks again" "$?"

echo "Test 11: a compile error blocks with each error once"
new_repo; echo '// edit' >> "$R/src/A/X.cs"; STUB_MODE=compile hook
[ "$RC" = 2 ]; check "exits 2" "$?"
echo "$ERR" | grep -q 'build is broken'; check "says the build is broken" "$?"
[ "$(echo "$ERR" | grep -c 'error CS0103')" = 1 ]; check "deduplicates the repeated error" "$?"
[ -n "$OUT" ]; check "stdout non-blank despite 'No such file' in stderr" "$?"

echo "Test 12: a NuGet restore/audit failure warns but never blocks"
new_repo; echo '// edit' >> "$R/src/A/X.cs"; STUB_MODE=restore hook
check "exits 0" "$RC"
echo "$OUT" | grep -q 'NU1903' && echo "$OUT" | grep -q 'NuGetAudit=false'; check "names the error and the workaround" "$?"

echo "Test 13: a missing SDK warns but never blocks"
new_repo; echo '// edit' >> "$R/src/A/X.cs"; HOTDICE_DOTNET=no-such-dotnet hook
check "exits 0" "$RC"; echo "$OUT" | grep -q 'SDK is not on PATH'; check "says the SDK is missing" "$?"

echo "Test 14: a hang is cut off by the deadline (no timeout(1) needed) and does not block"
new_repo; echo '// edit' >> "$R/src/B/Y.cs"; HOTDICE_TEST_ON_EDIT_TIMEOUT=1 STUB_MODE=hang hook
check "exits 0" "$RC"; echo "$OUT" | grep -q 'timed out'; check "says it timed out" "$?"

echo "Test 15: run from a subdirectory with no CLAUDE_PROJECT_DIR still finds the repo"
new_repo; echo '// edit' >> "$R/src/B/Y.cs"; CWD="$R/src/B" PROJECT_DIR="" hook
check "exits 0" "$RC"; grep -q 'B.Tests' "$WORK/calls"; check "ran B.Tests" "$?"

echo "Test 16: an untracked test file and a deleted source file are both seen"
new_repo; echo 'class T {}' > "$R/tests/A.Tests/New.cs"; hook
[ "$(calls)" = 1 ] && grep -q 'A.Tests' "$WORK/calls"; check "untracked file → A.Tests" "$?"
new_repo; git -C "$R" rm -q src/B/Y.cs; hook
grep -q 'B.Tests' "$WORK/calls"; check "deleted file → B.Tests" "$?"

echo "Test 17: a repo-wide build input runs every fast project"
new_repo; echo '<!-- x -->' >> "$R/Directory.Build.props"; hook
[ "$(calls)" = 2 ]; check "A.Tests and B.Tests, nothing slow" "$?"

echo "Test 18: outside a git repo, empty or junk stdin, or disabled — all silent no-ops"
mkdir -p "$WORK/plain"; CWD="$WORK/plain" PROJECT_DIR="$WORK/plain" hook
check "non-repo exits 0" "$RC"; [ -z "$OUT$ERR" ]; check "non-repo prints nothing" "$?"
new_repo; echo '// edit' >> "$R/src/A/X.cs"; hook 'not json'
check "junk stdin is treated as a normal stop" "$RC"
new_repo; echo '// edit' >> "$R/src/A/X.cs"; HOTDICE_TEST_ON_EDIT=0 hook
[ "$(calls)" = 0 ]; check "HOTDICE_TEST_ON_EDIT=0 disables it" "$?"

echo "Test 19: extra dotnet args are passed through"
new_repo; echo '// edit' >> "$R/src/B/Y.cs"; HOTDICE_TEST_ON_EDIT_ARGS='-p:NuGetAudit=false' hook
grep -q -- '-p:NuGetAudit=false' "$WORK/calls"; check "arg reaches dotnet test" "$?"

echo "Test 20: the real repo's graph maps a client-core change to its fast consumers only"
got="$(cd "$REPO_ROOT" && bash "$HOOK" --affected src/HotDice.Client/Foo.cs | xargs -n1 basename | sort | paste -sd' ' -)"
[ "$got" = "HotDice.ArchitectureTests.csproj HotDice.Client.Tests.csproj HotDice.LoadTests.Tests.csproj HotDice.SpaTests.csproj" ]
check "Client → Client.Tests, SpaTests, ArchitectureTests, LoadTests.Tests (got: $got)" "$?"
got="$(cd "$REPO_ROOT" && bash "$HOOK" --affected src/HotDice.Shell/MauiProgram.cs tests/HotDice.DeviceTests/X.cs tests/HotDice.WebTests/X.cs)"
[ -z "$got" ]; check "Shell/DeviceTests/WebTests changes run nothing" "$?"
got="$(cd "$REPO_ROOT" && bash "$HOOK" --affected tests/HotDice.LoadTests/Program.cs | xargs -n1 basename | sort | paste -sd' ' -)"
[ "$got" = "HotDice.LoadTests.Tests.csproj" ]
check "the load runner (a console app, #423) is never run as tests, only its unit tests (got: $got)" "$?"

echo "Test 22: the deadline spans ALL projects, not each one, and kills what it started"
new_repo; echo '// edit' >> "$R/src/A/X.cs"   # → A.Tests then B.Tests, 2 s each
start=$(date +%s); HOTDICE_TEST_ON_EDIT_TIMEOUT=3 STUB_MODE=hang STUB_HANG=2 hook; took=$(( $(date +%s) - start ))
echo "$OUT" | grep -q 'timed out'; check "4 s of work under a 3 s budget times out" "$?"
[ "$took" -le 6 ]; check "returned within the budget (took ${took}s)" "$?"
sleep 1; alive=0; for p in $(cat "$WORK/calls.pids" 2>/dev/null); do kill -0 "$p" 2>/dev/null && alive=1; done
[ "$alive" = 0 ]; check "no stub dotnet left running" "$?"

echo "Test 23: a restore error in one project does not hide a red test in another"
new_repo; echo '// edit' >> "$R/src/A/X.cs"; STUB_MODE_A_Tests=fail STUB_MODE_B_Tests=restore hook
[ "$RC" = 2 ]; check "blocks" "$?"
echo "$ERR" | grep -q 'Failed A.Tests.ScoreShould.CountFives'; check "reports the red test" "$?"

echo "Test 24: SDK problems the agent cannot fix warn instead of blocking"
new_repo; echo '// edit' >> "$R/src/B/Y.cs"; STUB_MODE=sdk hook
check "NETSDK1045 → exits 0" "$RC"; echo "$OUT" | grep -q 'NETSDK1045'; check "names it" "$?"
new_repo; echo '// edit' >> "$R/src/B/Y.cs"; STUB_MODE=nosdk hook
check "no compatible SDK (global.json) → exits 0" "$RC"; echo "$OUT" | grep -qi 'sdk'; check "says it is the SDK" "$?"

echo "Test 25: a lock left by a killed run (dead pid) is reclaimed at once"
new_repo; echo '// edit' >> "$R/src/B/Y.cs"
lock="$(git -C "$R" rev-parse --absolute-git-dir)/hotdice-test-on-edit/lock"; mkdir -p "$lock"; echo 999999 > "$lock/pid"
hook; [ "$(calls)" = 1 ]; check "ran despite the stale lock" "$?"

echo "Test 26: NuGet.config is a repo-wide build input"
new_repo; echo '<configuration/>' > "$R/NuGet.config"; hook
[ "$(calls)" = 2 ]; check "runs every fast project" "$?"

echo "Test 27: changing the dotnet args re-runs an unchanged tree"
new_repo; echo '// edit' >> "$R/src/B/Y.cs"; STUB_MODE=restore hook
HOTDICE_TEST_ON_EDIT_ARGS='-p:NuGetAudit=false' hook
[ "$(calls)" = 2 ] && tail -n1 "$WORK/calls" | grep -q NuGetAudit=false; check "re-ran with the new args" "$?"

echo "Test 21: the hook is wired as a Stop hook in the tracked settings"
grep -q '"Stop"' "$REPO_ROOT/.claude/settings.json" && grep -q 'test-on-edit.sh' "$REPO_ROOT/.claude/settings.json"
check ".claude/settings.json registers test-on-edit.sh on Stop" "$?"

echo ""
if [ "$fail" = "0" ]; then echo "All test-on-edit tests passed."; else echo "FAILURES above."; fi
exit "$fail"
