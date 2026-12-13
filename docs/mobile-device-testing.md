# Mobile device UI testing — runbook

The device tier (#339, [ADR 0011](decisions/0011-mobile-ui-test-driver.md)) drives the **real
packaged app** through one happy path per platform with **Appium**, against the app's **WebView
context**, and attaches screenshots + video to the PR. It proves only what it uniquely can (ADR 0010):
the app launches, renders in the WebView, and talks to a real network. Everything deeper is covered
by the device-free tiers.

- **Test project:** `tests/HotDice.DeviceTests` (kept out of `HotDice.sln`, like the shell).
- **One-command local run:** `tests/scripts/device-happy-path.sh` (see below).
- **Per-PR gate:** `.github/workflows/mobile-device-uitest.yml` (`CI - Mobile Device UI`) — one
  default phone per platform: an Android emulator and an iOS simulator.
- **Nightly breadth matrix:** `.github/workflows/mobile-device-nightly.yml`
  (`CI - Mobile Device Nightly`) — older/newer OS, tablet and low-end shapes; reports on its own.
- Both call the same two job definitions (`mobile-device-android.yml`, `mobile-device-ios.yml`), so a
  fix lands in both. See [CI: the per-PR gate and the nightly matrix](#ci-the-per-pr-gate-and-the-nightly-matrix).
- **Evidence on the PR:** the `deploy-device` job publishes the recording + per-state frames to
  **GitHub Pages** (`runs/{run_id}/device.html`, one section per platform) and upserts a PR comment
  with a pass/fail row per platform. The video plays
  **inline in the browser** there — the CI artifact zip only previews images, so the `.mp4` never
  actually played from the download. Same mechanism as the web E2E videos and storyboard screenshots
  (one `runs/{id}/` tree, one root table with a 📱 Device column, the shared `gh-pages-publish` lock).

## Running it locally

Everything is configured through `UITEST_*` environment variables, so the local run and CI run the
same test binary. Start the backend on this machine with scripted dice, boot a simulator/emulator,
then run the wrapper:

```bash
# 1. The backend (Postgres from docker-compose), on plain http with deterministic dice:
docker-compose up -d
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://0.0.0.0:5000 Dice__Scripted=true \
  dotnet run --project src/WebApp/WebApp.csproj --no-launch-profile

# 2a. Android (a booted AVD + `adb` on PATH):
UITEST_PLATFORM=android bash tests/scripts/device-happy-path.sh

# 2b. iOS (a booted simulator + Xcode; macOS only):
UITEST_PLATFORM=ios bash tests/scripts/device-happy-path.sh
```

On a Mac, port 5000 is usually taken by AirPlay Receiver — run the backend on another port and tell
the wrapper: `UITEST_BACKEND_URL=http://localhost:5080/ UITEST_APP_BACKEND_URL=http://localhost:5080`.

The wrapper builds the app with the right backend address baked in (unless `UITEST_APP_PATH` is
set), resolves and **pins** the device UDID, starts an Appium server and waits for it (unless
`UITEST_APPIUM_URL` is set), records video, runs the one UI class in isolation, and drops all
artifacts in `test-results/device/<platform>/`:

| File | What it is |
|---|---|
| `<platform>-happy-path.mp4` | the screen recording (the primary evidence; the run fails without it) |
| `<platform>-NN-<state>.png` | a device-level screenshot per state (`launch`, `lobby`, `signalr-join`, …) |
| `<platform>-NN-failure.html` | the WebView DOM at the moment of a failure |
| `device-info.txt` | the device, OS and **System WebView version** that was driven |
| `appium.log` | the Appium server log (on iOS it includes the WebDriverAgent `xcodebuild` output) |
| `ios-app.log` / `android-logcat.txt` | the app's own log — where a launch crash or a blank WebView explains itself |
| `backend.log` (CI) | the backend's log for the same run |
| `device-happy-path.trx`, `dotnet-test.log` | the test result and console output |

To choose the iOS simulator the way CI does: `bash tests/scripts/pick-ios-simulator.sh --family ipad`
prints a `udid=` you can boot (`xcrun simctl boot <udid>`) and pass as `UITEST_UDID`.

### The `UITEST_*` variables

| Variable | Meaning | Default |
|---|---|---|
| `UITEST_PLATFORM` | `android` or `ios`. Unset ⇒ the test **skips**. | `android` (wrapper) |
| `UITEST_APP_PATH` | Path to the built app (`.apk`/`.app`). | built by the wrapper |
| `UITEST_UDID` | Target device UDID/serial — **pin it** (see gotchas). | first booted device |
| `UITEST_APPIUM_URL` | Appium server URL. | started by the wrapper on `http://127.0.0.1:4723/` |
| `UITEST_BACKEND_URL` | The backend as seen **from this machine** — the test's "second player" join uses it. | `http://localhost:5000/` |
| `UITEST_APP_BACKEND_URL` | The same backend as seen **from inside the device**, baked into the app when the wrapper builds it. | Android `http://10.0.2.2:5000`, iOS `http://localhost:5000` |
| `UITEST_DIAG_DIR` | Screenshots/video/logs output dir. | `test-results/device/<platform>` |
| `UITEST_BUNDLE_ID` | iOS bundle id for (re)launch. | `com.davidacm.hotdice` |
| `UITEST_WDA_DERIVED_DATA` | iOS: derived-data directory of a prebuilt WebDriverAgent to start instead of compiling one. | unset (compile on demand) |

## Capture gotchas (symptom → cause → fix)

These are the reference app's hard-won lessons, ported because they each cost real debugging time.

### The video is truncated / won't play
- **Cause:** the recorder was ended with a plain `kill` (SIGTERM/SIGKILL). `simctl recordVideo` and
  `screenrecord` only flush and write the container's moov atom on **SIGINT**.
- **Fix:** finalize with `kill -INT "$REC_PID"` and **`wait`** for it before collecting the file. The
  wrapper's `finalize_recording` does exactly this; don't shortcut it.

### Screenshots come out empty / no PNGs in the artifact
- **Cause:** Appium's `GetScreenshot` (via the driver) silently no-ops in the Android **WebView**
  context, so driver-level frames never land.
- **Fix:** capture at the **device** level instead — `adb -s <udid> exec-out screencap -p` (Android) /
  `xcrun simctl io <udid> screenshot` (iOS), which grab the real framebuffer regardless of context.
  The `Evidence` helper does this; the wrapper then **fails the run if no `*.png` frames (or a
  blank/tiny video) were produced**, so a green result always carries real evidence.

### The wrong device is driven or recorded
- **Cause:** an unpinned run picks "the first booted device", and CI/local often has more than one
  (a leftover simulator, a second AVD). The driver attaches to one and the recorder to another.
- **Fix:** always resolve and **pin `UITEST_UDID`**, and pass that same UDID to `adb -s` /
  `simctl io <udid>`. The wrapper resolves once and exports it for both.

### `No WEBVIEW context appeared`
- **Cause:** the Hybrid app creates its WebView a beat after launch; querying contexts too early sees
  only the native context. On Android the WebView also needs to be debuggable and have a page.
- **Fix:** poll `driver.Contexts` until a `WEBVIEW_*` appears before switching (the harness does, up to
  the 120 s hydration timeout). On Android the driver sets `ensureWebviewsHavePages` +
  `nativeWebScreenshot`. A genuinely absent WebView after the timeout is the real bug the gate exists
  to catch — the #1 Hybrid store-rejection risk (`docs/mobile-strategy.md`).

### Flaky state between runs / a stale WebDriverAgent (iOS)
- **Cause:** reusing a process or an orphaned WDA session leaks driver/session state across tests.
- **Fix:** run the UI class **in isolation** (the wrapper filters to the single class; CI runs only
  this project). Kill stale WDA/simulators between runs if you see session-id errors.

### The emulator boot dominates the wall clock (Android CI)
- **Cause:** cold-booting an AVD every run is slow.
- **Fix:** CI uses `reactivecircus/android-emulator-runner` with **KVM** and an **AVD snapshot cache**
  keyed on the API level, image target, hardware profile and RAM, so subsequent runs restore from
  snapshot. Budget is ≲15 min/platform including boot + app build; if it drifts over, cut scope
  rather than raise the timeout (#339).

### The rendered Android app looks dated / an old-Chromium WebView
- **Cause:** the emulator's **System WebView**, not the Android version. The app is Blazor Hybrid, so
  that WebView renders the entire UI, and an emulator image has no Play Store to update it — it is
  frozen at whatever the image shipped with. At API 34 that is **Chromium 113**.
- **What does not fix it:** switching to the `google_apis` image. It was tried (#379): the run's own
  `device-info.txt` reported `com.google.android.webview 113.0.5672.136` — the same Chromium 113 — and
  on that image the emulator **screen stopped updating after launch**: the test passed, but all seven
  frames and the video showed the landing page. CI therefore stays on the AOSP `default` image.
- **Below the supported floor (Chromium 113, #416)** the app shows a "please update Android System
  WebView" page instead of the game — see the nightly section below.
- **Fix, if a newer WebView is ever needed:** install a current WebView APK into the emulator before
  the run, or use a newer API level. Read `device-info.txt` first — it records the WebView package and
  version of every run.
- **Aside:** emulator images are `userdebug` builds, which is why Appium can attach to the WebView of
  a **Release** APK there. A retail device (or a `google_apis_playstore` image) would refuse; build
  with `-p:HotDiceDeviceTest=true` for those, as the iOS job does.

### The test is green but every frame shows the same screen
- **Cause:** the device's display stopped refreshing (seen on the `google_apis` emulator image). The
  happy path drives and asserts on the **DOM**, so it passes anyway; the screenshots and the video
  then show only the first screen.
- **Fix:** the wrapper fails the run when five or more per-state frames contain fewer than three
  distinct images. Treat that failure as "the evidence is worthless", not as a flaky check.

### The app can't reach the backend from the emulator
- **Cause:** `localhost` inside the Android emulator is the emulator, not the host.
- **Fix:** the **app** uses `http://10.0.2.2:<port>` for the host loopback (`UITEST_APP_BACKEND_URL`,
  the wrapper's default), while the **test process** on the host keeps using `localhost`
  (`UITEST_BACKEND_URL`). iOS simulators share the host network, so both sides use `localhost` there.

### The app renders but nothing happens after "Start" (no lobby / stuck on the landing page)
- **Cause:** the backend round-trip (`POST /api/games`) never completed — either the backend is
  unreachable, or Android blocked the request as **cleartext** (http is disallowed by default).
- **Fix:** two parts. (1) Point the app at a reachable backend — the CI gate boots the real WebApp
  locally (`dotnet run` on plain http, Postgres service) and **bakes** its host-loopback address into
  the APK with `-p:HotDiceBackendUrl=http://10.0.2.2:5000` (a device can't read the host's
  `HOTDICE_BACKEND_URL` env var). (2) Allow cleartext to that host: `network_security_config.xml`
  permits http **only** to `10.0.2.2`/`localhost`, so a dev/CI build reaches a local backend while
  everything else stays HTTPS-only. Running against the *deployed* backend is #345's post-deploy job.
- **Aside:** in Blazor Hybrid, navigation doesn't change the WebView's document URL — detect a page by
  its DOM (`[data-testid='lobby']`), never by `driver.Url`.

### iOS: the build fails with "requires Xcode X.Y" (or MT7199, a missing scene manifest)
- **Cause:** the .NET iOS SDK builds only with the Xcode whose **major.minor matches its own**, and
  both sides move: `dotnet workload install` floats to the newest iOS SDK, and a runner image's
  default Xcode changes on its own schedule. (This is what broke the iOS build on `main`: the
  workload moved to the iOS 27 SDK while `macos-latest` still defaulted to Xcode 26.) Separately, an
  app built with the iOS 27 SDK must use the **UIKit scene lifecycle** or it crashes at launch; the
  build stops with **MT7199** if `UIApplicationSceneManifest` is missing from `Info.plist`.
- **Fix:** iOS jobs run on the **`xcode-27`** runner image, and the `setup-maui` action reads the
  required version from the installed SDK pack and selects that Xcode
  (`.github/scripts/select-xcode.sh`). When the runner has no matching Xcode the step fails early and
  lists what is installed — move to an image that ships it. The scene manifest and
  `Platforms/iOS/SceneDelegate.cs` are in the shell; the iOS job asserts both are in the built bundle.

### iOS: `No WEBVIEW context appeared`, although the app is plainly on screen
- **Cause:** since iOS 16.4 a `WKWebView` is only visible to the Web Inspector — and therefore to
  Appium — when the app marks it **inspectable**. MAUI does that only when the BlazorWebView developer
  tools are on, which the shell enables only in Debug.
- **Fix:** build the app under test with **`-p:HotDiceDeviceTest=true`** (the iOS job and the wrapper
  do). That switch turns the developer tools on in a Release build; a store build never passes it, so
  a shipped app stays non-inspectable. The harness also retries the context switch, because the
  context can be listed a moment before it is attachable.

### iOS: the app renders but nothing happens after "Start"
- **Cause:** App Transport Security blocks cleartext `http://` by default, so the request to the
  CI-local backend never leaves the app.
- **Fix:** the same `HotDiceDeviceTest` switch merges a partial `Info.plist`
  (`src/HotDice.Shell/DeviceTest/ios-local-networking.plist`) that sets `NSAllowsLocalNetworking` —
  cleartext to **local** addresses only. It is the iOS counterpart of Android's
  `network_security_config.xml`, except that it is absent from a normal build altogether.

### iOS: the session takes minutes to start, or times out creating it
- **Cause:** the first XCUITest session on a fresh machine compiles **WebDriverAgent** with
  `xcodebuild`. On a CI runner that is minutes, far beyond the driver's 60 s default.
- **Fix:** CI compiles the agent in its own step (`xcodebuild build-for-testing` on the driver's
  `WebDriverAgent.xcodeproj`) and passes the result to the test as `UITEST_WDA_DERIVED_DATA`, which
  the harness turns into `usePrebuiltWDA` + `derivedDataPath`. Without that variable the driver
  compiles on demand; the harness allows for it with long `wdaLaunchTimeout`/`wdaConnectionTimeout`
  and client timeouts, and sets `showXcodeLog` so the build output is in `appium.log`. Locally, the
  second run reuses the built agent and starts in seconds.

### iOS: the simulator "restarts with the window visible" and the recording stops
- **Cause:** the XCUITest driver, finding a simulator booted without a window, shuts it down and
  boots it again with one. On the hosted runner that took 3.5 minutes, and it ends the
  `simctl recordVideo` that was already attached.
- **Fix:** the harness sets the `isHeadless` capability, so a headless simulator is used as it is.

### iOS CI: the job spends most of an hour before the test even starts
- **Cause:** two silent steps, measured on the first run of the gate. A plain **Release** simulator
  build sat in the trimmer/AOT step ("Optimizing assemblies for size") for **28 minutes**, and a
  *second* `dotnet workload install` (for `wasm-tools`) spent **10 minutes** garbage-collecting packs
  after its downloads had finished. Together they ran the job into its timeout.
- **Fix:** the gate builds the simulator app with `-p:UseInterpreter=true -p:MtouchLink=None` — still
  Release, but with no trimming and no AOT. Nothing is lost: a store build for a real device is fully
  AOT-compiled and a simulator build never is, so a simulator cannot vouch for that step either way.
  And `setup-maui` installs every workload in **one** command (`extra-workloads: wasm-tools`).

### iOS CI: the backend is not on port 5000, and Postgres is not a container
- **Cause:** macOS's AirPlay Receiver listens on port 5000, and macOS runners have no Docker.
- **Fix:** the iOS job runs the backend on **5080** and installs Postgres with Homebrew, running it
  as a plain process for the life of the job. Everything else about the backend is identical.

### The simulator the job asked for does not exist
- **Cause:** runner images replace simulator models and iOS runtimes every few weeks; a hard-coded
  "iPhone 16 / iOS 18.5" breaks the day the image drops it.
- **Fix:** jobs describe a **shape**, not a name — `tests/scripts/pick-ios-simulator.sh` picks a
  family (`iphone`/`ipad`), optionally narrowed by a name pattern, on the `newest` or `oldest`
  installed runtime, and prints what it chose. A miss fails with the list of what is installed.

## What the happy path proves

Launch (no blank WebView) → enter a name → start a game → a **SignalR-pushed** lobby update (a second
player joins from outside the device) → roll → set a die aside → **keep** (asserting the turn score
banks). Die faces aren't in the DOM (a 3-D CSS cube) and Appium can't intercept the `/rolls` response
the way Playwright does, so Keep needs a guaranteed scoring die: the gate boots the backend with
**`Dice:Scripted=true`** (a config-gated host seam — every roll is six 1s, so slot 0 always scores;
production never sets it). To pick the dice to tap, the test reads the roll from the backend
(`GET /api/games/{id}`, tray order) and chooses a single 1, else a single 5, else a three of a kind
(`ScoringPick`, unit-tested in the gate's preflight). With scripted dice that is always slot 0.
Against a **deployed** backend (#345, below) the dice are real. On the ~2% of rolls with none of those
the run ends after the roll with a `keep-not-exercised.txt` breadcrumb and a ⚠️ line in the summary,
and it does not fail.

## CI: the per-PR gate and the nightly matrix

| | `CI - Mobile Device UI` (per PR) | `CI - Mobile Device Nightly` |
|---|---|---|
| Runs when | a PR touches mobile code, the device tests, or the gate's own files | 07:23 UTC daily; manually; and on a PR when the `run-device-nightly` label is applied |
| Android | API 34, default phone | API 31 (older OS), API 36 (newest OS), `pixel_tablet`, `small_phone` with 1.5 GB RAM (low-end) |
| iOS | an iPhone on the newest installed runtime | an iPhone on the **oldest** installed runtime, an iPad, the entry-level "e" iPhone |
| A failed happy path | is reported, does **not** fail the check (`blocking: false`) | **fails the run** (`blocking: true`); the Android API 31 cell checks the WebView-update page instead (#416) |
| Reports to | one upserted PR comment (a row per platform) + a Pages page with both recordings | its own run status + the run summary (a section per cell and a roll-up); never a PR |
| Evidence | Pages `runs/{run_id}/device.html`, artifacts `device-<platform>-<run_id>` | artifacts `device-nightly-<platform>-<cell>-<run_id>` |

**Reading a nightly failure.** Open the run: the summary names the cell, the device, the OS and the
WebView version. Download that cell's artifact and start with the video, then `appium.log` and the
app log. A cell that fails every night for a platform reason (for example a System WebView too old to
run Blazor) is a finding about what the app supports — record it and change the matrix, don't leave
it red. GitHub disables scheduled workflows in a repository with no activity for 60 days; re-enable
it from the Actions tab if the nightly has gone quiet.

**The supported Android System WebView floor is Chromium 113 (#416).** It is what CI's API 34
emulator ships and the per-PR happy path proves works; it lives in one constant,
`WebViewSupport.MinimumChromiumMajor` (`src/HotDice.Client/Platform/WebViewSupport.cs`). On launch the
Android shell reads the System WebView's user agent natively (`Platforms/Android/WebViewGate.cs`)
**before** it builds the BlazorWebView page; below the floor it shows a native "Please update Android
System WebView" page (`WebViewUpdateRequiredPage`, with an *Open Play Store* button for
`com.google.android.webview`) and Blazor never starts. An unreadable version is let through. The
minimum Android version stays API 24 — a real device of any age updates its WebView from the Play
Store. The web site and iOS never run the check (guarded by `WebViewFloorWiringShould`).

So the nightly's **Android API 31 cell** (System WebView Chromium 91) does not run the happy path: it
runs `WebViewUpdateRequiredShould` (`UITEST_SCENARIO=webview-update`, the `scenario` input of
`mobile-device-android.yml`), which asserts the update page appears in the native context and that no
WEBVIEW context is ever created. It is blocking like every other cell. The API 34 and 36 cells keep
running the happy path. To try it locally on an old image:
`UITEST_SCENARIO=webview-update UITEST_PLATFORM=android bash tests/scripts/device-happy-path.sh`.
Raising the floor is a one-line change to the constant (and to this paragraph); move the nightly's
cells so one stays below it and one at or above it.

**iOS breadth is limited to what the runner image installs** — currently three minor versions of one
major iOS release. Covering an older *major* would mean downloading a multi-gigabyte simulator
runtime on every run; it is deliberately not done.

**Flipping the per-PR gate to required (#339's last box).** The gate stays non-blocking until it has
been green on **both** platforms across a week of real PRs. When it has, make the flip one visible
commit: set `blocking: true` on the `android` and `ios` jobs in `mobile-device-uitest.yml`, then mark
the two `… / Happy path` checks required in the branch protection for `main`. If it turns flaky
afterwards, fix the flake or flip it back in an equally visible commit — never skip the test.

## Validating a deployment: the post-deploy and released-app smokes (#345)

Both reuse `mobile-device-android.yml` (the same job as the gate and the nightly). Android only,
because they validate the *deployment* and not the device matrix. Both are **report-only**: a failure
turns that run red and uploads the evidence, and nothing is rolled back.

| | `CD - Mobile Post-Deploy Smoke` (`mobile-post-deploy.yml`) | `released-android-smoke` in `CD - Mobile Store Release` |
|---|---|---|
| Runs when | a backend roll finished: `CI - Image` → `app-release.yml` on main, or a dispatched `CD - App Release`. Chained with `workflow_run` so the ~30-minute emulator run stays out of the `workload-deploy` lock. | after an approved Google Play internal upload (see [`mobile-store-release.md`](mobile-store-release.md#release-channel-checks-345)) |
| App | built from the merged source with the **deployed URL baked in** (`backend-url`) | the **released `.aab`**, converted by bundletool to the universal APK Play serves |
| Backend | the URL the roll just deployed (the `deployed-url` artifact of that run) | production (`HOTDICE_PUBLIC_URL`, default `https://hotdice.davidacm.dev`) |
| Before driving | polls `/health/ready` (`.github/scripts/wait-ready.sh`, the same gate as the web smoke) for 240 s; fails with *"Deployment not ready (…) after 240s"* if it never settles | same |
| Evidence | artifact `post-deploy-device-android-<run_id>` + a run summary with the App Insights window link (`.github/scripts/appinsights-smoke-link.sh`, the web smoke's link) | artifact `released-device-android-<run_id>` + the *Release-channel checks* summary |
| Skips | with a notice, when nothing was rolled (workload not provisioned / deploy disabled) | when the Play upload did not run |

What it catches that the web smoke can't: the app origin's CORS, auth without a same-origin cookie, TLS
from the device's network stack, and SignalR over the real network.

**Run it by hand:** Actions → *CD - Mobile Post-Deploy Smoke* → *Run workflow* with `base_url` = the
deployed app's URL (the `CD - App Release` summary prints it). It must be a backend that allows
anonymous play (`Auth__RequireAuthorization=false`, as deployed).

**Proven before merge, and not:** the scripts are tested in `CI - Mobile Scripts`. That covers the
readiness gate, the window link, the URL resolution and the reusable-workflow wiring. `CI - Mobile
Device (.aab path)` runs a source-built `.aab` through the same bundletool conversion on every PR
that touches the reusable job. Driving a *deployed* backend and a *released* bundle only happens on
main, after a roll or an approved upload.

### Post-deploy smoke failed — what a human does

1. **Open the run summary.** It says which of three things happened: the deployment never became
   ready, the job failed in setup, or the happy path failed. Open the App Insights link (same query
   as the web smoke, scoped to the smoke window) to see the server side of the failure.
2. **Never became ready** (*"Deployment not ready … after 240s"*): the new revision is unhealthy. This
   is a backend incident, not a mobile one. The web `post-deploy-e2e` in the same roll will likely be
   red too. **Roll back the image:** dispatch *CD - App Release* with `image_tag` = the last good
   commit SHA (`infra/OPERATIONS.md`). That roll re-triggers this smoke.
3. **Happy path failed** (and the web smoke passed): download `post-deploy-device-android-<run_id>`.
   Watch the video and read `dotnet-test.log`, the `failure` frame and page source, and the app log.
   The step it stopped at points to the cause:
   - no lobby after *Start* → the app cannot reach the API (CORS, TLS, or a wrong URL);
   - roster never grows to 2 → SignalR from the device (WebSockets through the ingress, or the hub path);
   - roll/keep → an API contract drift between the shell and the backend.
   If the deployed backend is broken for the app, **roll back** as in step 2 and open an issue
   with the run link. If the break is on the app side (a URL or a CORS origin the shell needs), fix
   it forward.
4. **Setup failed** (emulator boot, an npm or Appium hiccup): re-run the failed jobs. Don't roll back.

