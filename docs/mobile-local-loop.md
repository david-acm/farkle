# Local run loop (web + mobile)

How to run HotDice on your own machine against a **local** backend, from code change to the app on
a simulator or emulator, and where everything lands. The mobile analogue of the reference app's
offline mode (`start-local-api.sh`); decided in [ADR 0009](decisions/0009-mobile-practice-port-for-hotdice.md),
built in #342. For the on-device *test* (Appium, evidence capture) see
[`mobile-device-testing.md`](mobile-device-testing.md).

## One command

```bash
tests/scripts/run-local.sh web        # backend + WASM site → http://localhost:5000
tests/scripts/run-local.sh android    # + build, install and launch the shell on an emulator/device
tests/scripts/run-local.sh ios        # + build, install and launch the shell on a booted simulator (macOS)
tests/scripts/run-local.sh android --dry-run        # print the plan, run nothing
tests/scripts/run-local.sh android --scripted-dice  # every roll is six 1s (a guaranteed scoring die)
```

What it does, in order:

1. **Postgres.** Uses `HOTDICE_PG` if set; otherwise anything already listening on `:5432` with the
   development credentials from `appsettings.Development.json`; otherwise starts the compose service
   (`docker compose up -d postgres`, password `farkle_dev_password` to match) and waits until it accepts
   TCP connections (`HOTDICE_PG_TIMEOUT`, default 60 s) — the backend's startup migration has no retry.
2. **Backend.** Reuses a backend that already answers `GET /health/ready` on `HOTDICE_PORT` (default
   5000), so running the script twice is safe. Otherwise it builds the WebApp (in the foreground, no clock — a cold
   WASM build is slow), then boots it with `dotnet run --no-launch-profile --no-build` on plain http, with the same environment as the CI device gate
   (`Development`, `http://0.0.0.0:5000`, auth off), and waits for readiness (`HOTDICE_READY_TIMEOUT`,
   default 180 s of startup, after the build). If the backend dies or never becomes ready, the last 30 log lines are printed.
3. **The app.** For `android`/`ios`, `dotnet build -t:Run` builds, installs and launches the shell
   with the backend's address **baked in** (`-p:HotDiceBackendUrl=…`, #336). A device cannot read the
   host's `HOTDICE_BACKEND_URL` environment variable, so the value has to be baked in.
4. **Foreground until Ctrl-C.** Ctrl-C stops the backend the script started, together with the app
   process that `dotnet run` spawned. A backend that was already running before the script started
   is left alone.

## Which backend address the device gets

| Target | Baked `HotDiceBackendUrl` | Why |
|---|---|---|
| Android emulator (`emulator-*`) | `http://10.0.2.2:5000` | The emulator's alias for the host loopback (same as `device-happy-path.sh`). |
| Android physical device | `http://localhost:5000` + `adb reverse tcp:5000 tcp:5000` | The tunnel makes the phone's own localhost the host's. |
| iOS simulator | `http://127.0.0.1:5000` | The simulator shares the Mac's network stack. |

Android only permits cleartext http to `10.0.2.2` and `localhost`
(`Platforms/Android/Resources/xml/network_security_config.xml`). Every other host stays HTTPS-only.

## Pin the device

When several emulators or simulators are booted, an unpinned build can install onto the wrong one.
The script always pins exactly one device: `HOTDICE_DEVICE` if set, otherwise the first attached
device (it prints a note when there was a choice). The Android build passes
`-p:AdbTarget=-s <serial>`. The iOS build passes `-p:_DeviceName=:v2:udid=<udid>` and
`-p:RuntimeIdentifier=iossimulator-arm64` (`-x64` on an Intel Mac).

```bash
adb devices                                  # Android serials
xcrun simctl list devices booted             # iOS UDIDs
emulator -avd <name> &                       # boot an Android emulator
xcrun simctl boot <udid> && open -a Simulator
```

## Where things land

| What | Where |
|---|---|
| Backend log | `test-results/local/backend.log` |
| Android build (`.apk`) | `src/HotDice.Shell/bin/<Configuration>/net10.0-android/` |
| iOS build (`.app`) | `src/HotDice.Shell/bin/<Configuration>/net10.0-ios/iossimulator-*/` |
| Device happy-path evidence | `test-results/device/<platform>/` (from `device-happy-path.sh`) |

`test-results/` is git-ignored.

## The fast inner loop around it

- **Stop hook (`.claude/hooks/test-on-edit.sh`).** At the end of every agent turn it runs the fast
  test projects that the uncommitted changes can affect: the projects that own a changed file, plus
  the test projects that reference them. It never runs WebTests, E2E or device tests. To see what it
  would run, use `.claude/hooks/test-on-edit.sh --affected`. To turn it off for one session, set
  `HOTDICE_TEST_ON_EDIT=0`. It does nothing on a machine without the SDK.
- **`/verify`** (`.claude/commands/verify.md`). Runs the fast gate, launches the affected target
  with this script, drives the flow the change touches, and reports each step as passed, failed or
  skipped.

## Verified so far

| Step | Status |
|---|---|
| `web`: Postgres → backend boot → `/health/ready` → API flow (create, join ×2, begin, roll with scripted dice) → SIGTERM stops the backend and its child | Run for real on Linux (#342) |
| Device pinning, per-platform URLs, `adb reverse`, backend reuse, cleanup, and the error paths | Covered by `tests/scripts/run-local.test.sh` with stubbed tools (CI - Tooling Scripts, Linux + macOS bash 3.2) |
| `android` on a real emulator or device (the `-t:Run` deploy and the app reaching the backend) | **Not yet run on hardware** |
| `ios` on a real simulator, including whether ATS allows the plain-http loopback (Info.plist has no `NSAppTransportSecurity` exception) | **Not yet run on hardware** |

Whoever first runs the two unverified rows on a Mac or an emulator should update this table with
what happened.
