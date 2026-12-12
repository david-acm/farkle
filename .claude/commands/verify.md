---
description: Verify the current change end to end — fast gate, the affected target, the real flow — and report faithfully
argument-hint: [what the change is supposed to do]
---

Verify the uncommitted and branch changes (`git diff origin/main...HEAD` plus `git status`) actually work. The claim being checked: $ARGUMENTS (if empty, derive it from the diff and the issue in the branch name).

Work through these in order. A step you cannot run is **skipped, not passed** — say which and why.

1. **Scope.** List the changed projects and decide the affected targets: domain/server (`src/HotDice`, `src/WebApp`), shared UI (`src/HotDice.Ui`, `src/Blazor.Dice`, `src/WebApp.Client`), client core (`src/HotDice.Client`, `src/HotDice.Shared`), mobile shell (`src/HotDice.Shell`), tooling (`.claude/`, `tests/scripts/`, `.github/`).
2. **Fast gate.** Run the fast tests the change can affect — exactly the set the Stop hook picks:
   `.claude/hooks/test-on-edit.sh --affected` lists them; run each with `dotnet test <project>`. If restore fails on NuGet audit advisories that predate the change, add `-p:NuGetAudit=false` on the command line (never in a file) and say you did. Server slices also need `dotnet test tests/HotDice.WebTests/HotDice.WebTests.csproj` (Docker or `FARKLE_TEST_PG`). Tooling: the matching `bash tests/scripts/*.test.sh`.
3. **Generated-code drift**, if a DTO, route, endpoint or handler changed: regenerate per CLAUDE.md (`codegen write`; `swagger.json` + Kiota) and confirm `git status` shows no unexpected diff.
4. **Launch the affected target against the local backend:** `tests/scripts/run-local.sh web` (add `--scripted-dice` when a flow needs a guaranteed scoring roll), or `android` / `ios` when a booted emulator/simulator exists. On a machine without one (cloud sessions, Linux for iOS), the mobile launch is **skipped** — say so; the shell's compile gate is CI's `CI - Mobile Shell`.
5. **Drive the specific flow the change affects** — not a generic smoke:
   - API/domain: call the endpoints the change touches against the running backend (`curl`, request shapes from `src/WebApp.Client/swagger.json`), including one error path, and show the responses.
   - Web UI: `PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH=… dotnet test tests/HotDice.E2eTests/HotDice.E2eTests.csproj --filter "FullyQualifiedName~GameHappyPath"`, and for layout changes `--filter "Category=Storyboard"`; open the frames in `test-results/storyboard/` and check the no-scroll rule at all three viewports.
   - Mobile: `UITEST_PLATFORM=android bash tests/scripts/device-happy-path.sh` on a booted device, then open the screenshots/video it writes under `test-results/device/` and confirm the change is visible. Device tests never run from the Stop hook.
6. **Stop what you started** (Ctrl-C / `kill` the run-local process by its id) and leave the tree as you found it.

Report as a short table — step, command, result (passed / **failed** with the failing output / **skipped** with the reason) — then one line on what this does and does not prove. Never write "verified" for a step that did not run, and never call a green test with a blank screenshot or recording evidence.
