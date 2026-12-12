# Privacy policy, support URL and the data inventory

Both stores refuse a listing without a public privacy-policy URL, and Apple also requires a support
URL. This runbook covers publishing them, and holds the **data inventory** — the single list of what
HotDice actually handles — that the policy and all three store declarations
([`play-data-safety.md`](play-data-safety.md), [`app-store-privacy-and-age-rating.md`](app-store-privacy-and-age-rating.md),
[`ios-privacy-manifest.md`](ios-privacy-manifest.md)) are derived from. **When the app's data handling
changes, change this inventory first**, then the three declarations.

| | |
|---|---|
| **Who** | Owner (contact address, review, sign-off); a developer for the two web pages |
| **Cost** | None |
| **Lead time** | One small PR for the pages, plus the owner's read-through |

## Data inventory (as of the commit that added this file)

Each row was read from the code, not assumed. Re-check the "Evidence" file when in doubt.

| Data | Leaves the device? | Stored where | Required to play? | Evidence |
|---|---|---|---|---|
| **Display name** the player types | Yes — to the HotDice server; shown to the other players in the game | Game event stream in PostgreSQL (kept with the game); also appears in diagnostics because whole game events are logged | Yes | `JoinPlayerRequest` in `src/HotDice.Shared/Contracts/HttpRequests.cs`; `GameTelemetry.Log` in `src/HotDice/Application/GameTelemetry.cs` logs `{@GameEvent}` |
| **Gameplay actions** (rolls, kept dice, scores, game code, seat number) | Yes | Game event stream; diagnostics | Yes | `src/HotDice/Domain/GameAggregate/GameEvents.cs` |
| **Feedback** — free-text message, thumbs up/down, and the game/seat/stage/route it was sent from | Yes, only if the player sends feedback | `feedback-{sessionId}` event stream | **No — optional** | `src/HotDice/Domain/Feedback/FeedbackEvents.cs`, `src/HotDice/Features/Feedback/SubmitFeedbackEndpoint.cs` |
| **Feedback session id** — a random GUID generated in the app, kept in the WebView's local storage | Yes, only with feedback | Stream key of the feedback stream | No | `src/HotDice.Ui/Services/FeedbackService.cs` |
| **Request diagnostics** — time, URL, status, duration of each API call, plus a city/country estimated from the IP address | Collected by the server about every request | Azure Application Insights / Log Analytics | Yes (cannot be turned off by the player) | `src/WebApp/Telemetry/`; IP handling per Microsoft: the address is used for a geolocation lookup and `0.0.0.0` is stored (<https://learn.microsoft.com/azure/azure-monitor/app/ip-collection>) — `infra/modules/workload.bicep` does not set `DisableIpMasking` |
| **On-device state** — display name and seat for the current game; the feedback session id | No | WebView session/local storage inside the app sandbox | — | `src/HotDice.Ui/Pages/Game/Game.razor.cs` |

**Not handled by the mobile app:**

- **No account, email or password.** The server has register/login endpoints (`src/WebApp/Auth/`) but
  the shared UI has no sign-in screen and production runs with `Auth__RequireAuthorization=false`
  (`infra/OPERATIONS.md`, "Auth model").
- **No client analytics or crash SDK.** The Application Insights browser SDK is rendered only by the
  web host (`src/WebApp/Components/App.razor`); the app's own page
  (`src/HotDice.Shell/wwwroot/index.html`) does not load it, so the UI-intent telemetry calls are
  no-ops in the app.
- **No ads and no advertising identifier**, no purchases, no location permission, contacts, camera,
  microphone or photos. Android requests only `INTERNET` and `ACCESS_NETWORK_STATE`
  (`src/HotDice.Shell/Platforms/Android/AndroidManifest.xml`).
- **Third parties:** Microsoft Azure only, as the hosting provider acting on the owner's behalf.

> If any lane adds an SDK to the shell, a sign-in screen, the App Insights script to the app page, or
> a new permission, this table and the three declarations are wrong until updated. Issue #277
> (feedback icon and rage-click telemetry) is the most likely next change.

## What is missing today

1. **There is no `/privacy` or `/support` page in the web app.** `src/HotDice.Ui/Pages/` has Home,
   About, Scoring and Release notes only. The listing files already point at
   `https://hotdice.davidacm.dev/privacy` and `/support`
   (`assets/appstore/en-US/privacy_url.txt`, `support_url.txt`, `assets/play/en-US/privacy_url.txt`).
   Adding the two pages is UI work in `src/HotDice.Ui` and was outside issue #341's docs-and-assets
   lane; it needs its own small PR. Google additionally requires the policy to be reachable **inside
   the app** (a link is enough) — putting the pages in the shared UI satisfies that for web and
   mobile at once.
2. **A contact address.** The draft uses the placeholder `<SUPPORT_EMAIL>`. It must be an address the
   owner reads; it will be public. (Google also shows the developer account email on the listing.)
3. **The publisher's legal name** (`<PUBLISHER_NAME>` in the draft, `<LEGAL_NAME>` in
   `assets/appstore/en-US/copyright.txt`).
4. **The backend must stay up.** `infra/OPERATIONS.md` describes a scheduled provision/teardown of the
   workload resource group, and a teardown deletes the database. A store reviewer or tester who opens
   the app while the backend is down sees an app that cannot start a game — the most likely cause of
   a rejection — and the privacy/support URLs go dark with it. Before submitting to either store,
   either disable the teardown schedule (`LIFECYCLE_ENABLED`) or host the two pages somewhere that
   survives it. ⚠️ **Owner decision.**

## Steps

1. Owner: read `assets/legal/privacy-policy.md` against the inventory above. Fill in
   `<PUBLISHER_NAME>`, `<SUPPORT_EMAIL>` and `<EFFECTIVE_DATE>`. Change anything that is not true.
2. Developer: add `/privacy` and `/support` pages to `src/HotDice.Ui/Pages/` rendering that text
   (support page: the contact address, a link to the GitHub issue tracker, and the deletion-request
   instructions), link both from the About page, and capture storyboard evidence as for any UI change.
3. Deploy, then check both URLs **from a private browser window on a phone network** — the stores
   require them to load without sign-in.
4. Flip the three `*_url` entries and `legal.privacy-policy` from `draft` to `ready` in
   `assets/manifest.json`.

## Verify

- `curl -sS -o /dev/null -w '%{http_code}\n' https://hotdice.davidacm.dev/privacy` prints `200`
  (and likewise `/support`). These could **not** be checked from the authoring environment, whose
  network policy blocks that host.
- The page text matches `assets/legal/privacy-policy.md` at the commit being submitted.

## Owner sign-off

Recorded in the table in [`store-readiness.md`](store-readiness.md): the policy text, the contact
address, and the backend-availability decision.

## What depends on this

- `play-data-safety.md` (privacy-policy URL field; deletion-request URL),
  `app-store-privacy-and-age-rating.md` (privacy-policy URL), both store listings (support URL).
- Any submission for review in [`store-testing-tracks.md`](store-testing-tracks.md).
