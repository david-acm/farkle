---
name: verify
description: Verify the current HotDice change end to end — the affected fast tests, the target app against a local backend, and the real flow it changes — and report each step as passed, failed or skipped.
---

# Verify a HotDice change

The procedure is shared with Claude Code's `/verify` command so the two agent tools never drift:
**follow [`.claude/commands/verify.md`](../../../.claude/commands/verify.md) step by step** (treat
`$ARGUMENTS` there as the claim you are verifying).

Key tools it relies on:
* `.claude/hooks/test-on-edit.sh --affected` — lists the fast test projects your uncommitted changes can affect.
* `tests/scripts/run-local.sh web|android|ios [--scripted-dice]` — one command to run the app against a local backend.
* `tests/scripts/device-happy-path.sh` — the on-device happy path and its evidence (needs a booted emulator/simulator).

A step you could not run is reported as **skipped** with the reason, never as passed.
