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
| **Display name** the player types | Yes — to the HotDice server; shown to the other players in the game, readable by anyone who has the six-digit game code (reading a game needs no login), and, once the game finishes, also listed in the public game history (`GET /api/games/history`, no login, and the `/history` page), which shows every finished game's display names, scores, winner and start/finish times and can be searched by name (`src/HotDice/Features/GetGameHistory/`, #391) | Game event stream in PostgreSQL (kept with the game). **Not sent to analytics or diagnostics** — see the note under this table | Yes | `JoinPlayerRequest` in `src/HotDice.Shared/Contracts/HttpRequests.cs`; `PlayerJoined` in `src/HotDice/Domain/GameAggregate/GameEvents.cs` |
| **Gameplay actions** (rolls, kept dice, scores, game code, seat number) | Yes | Game event stream. Diagnostics see each action only as a request (its URL carries the game code and seat number) | Yes | `src/HotDice/Domain/GameAggregate/GameEvents.cs`; routes in `src/HotDice/Features/*/` |
| **Feedback** — free-text message, thumbs up/down, the route, the game code, the player's seat number and the game stage, plus the server's timestamp | Yes, only if the player sends feedback | `feedback-{sessionId}` event stream, and a read model of feedback indexed by game | **No — optional** | `src/HotDice/Domain/Feedback/FeedbackEvents.cs`, `src/HotDice/Features/Feedback/SubmitFeedbackEndpoint.cs`, `src/HotDice.Ui/Services/FeedbackService.cs`. **Written for the state after pull request #401 (issue #277) merges**: on `main` before it, the UI sends only the message, thumbs choice, game code and route. Because the seat number and game code travel with the message, feedback can be tied to a seat — and so to a display name — in that game |
| **Feedback session id** — a random GUID generated in the app, kept in the WebView's local storage | Yes, only with feedback | Stream key of the feedback stream | No | `src/HotDice.Ui/Services/FeedbackService.cs` |
| **Request diagnostics** — time, URL, status, duration of each API call, plus a city/country estimated from the IP address | Collected by the server about every request | Azure Application Insights / Log Analytics | Yes (cannot be turned off by the player) | `src/WebApp/Telemetry/`; IP handling per Microsoft: the address is used for a geolocation lookup and `0.0.0.0` is stored (<https://learn.microsoft.com/azure/azure-monitor/app/ip-collection>) — `infra/modules/workload.bicep` does not set `DisableIpMasking` |
| **Client description** — the `User-Agent` header the API client and the SignalR client attach to each request (library and runtime versions, operating system) | Yes, on every request | ⚠️ Not confirmed whether the diagnostics service stores it; treat as part of request diagnostics | Yes | Set by the Kiota and SignalR client libraries, not by HotDice code |
| **On-device state** — display name and seat for the current game; the feedback session id | No (on Android, `android:allowBackup="true"` in the manifest means the device's own cloud backup may include it) | WebView session/local storage inside the app sandbox | — | `src/HotDice.Ui/Pages/Game/Game.razor.cs` |

**Domain events and display names are not in diagnostics.** `GameTelemetry.Log`
(`src/HotDice/Application/GameTelemetry.cs`) would log whole game events — names included — but on
`main` **nothing calls it** outside a unit test: the `GameTelemetryHandler` that `CLAUDE.md` describes
does not exist. So today no domain event and no display name reaches Application Insights. Issue #242
is restoring domain-event telemetry and has been told **not to send display names**. This inventory
and the store answers are written for that state: names are stored with the game, visible to
anyone with the game code and, for finished games, in the public game history, and are not used
for analytics. If that work ever does send names, the
Play "Name" and Apple "User ID" rows gain the Analytics purpose and the policy must say so.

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

**The website handles more than the app does.** The declarations in the store runbooks describe the
**mobile app**; the privacy policy has to cover both. On the web only:

- the Application Insights browser SDK is loaded (`src/WebApp/Components/App.razor`) and sets its
  default `ai_user` / `ai_session` cookies, and UI-intent events are sent to it;
- on the game page it also calls `setAuthenticatedUserContext(…, true)` (`farkleTelemetry.setPlayer`,
  invoked from `src/HotDice.Ui/Pages/Game/Game.razor.cs`), which writes an **`ai_authUser` cookie
  holding the game code and player number** (synthetic ids, no name);
- the SDK buffers unsent telemetry in the browser's session storage (`AI_buffer`, `AI_sentBuffer`);
- once pull request #406 (issue #242) merges, the website's realtime telemetry also carries timing and
  health fields — `messageType`, `transitMs`, `clockOffsetMs`, `clockRttMs`, `durationMs`, `applyMs`,
  `recovered`, `drift` — keyed on game code and seat number, with no display name (that pull request
  pins the absence of names with a unit test);
- the page loads fonts from `fonts.googleapis.com` (same file), so Google receives web visitors' IP
  addresses.

Neither is loaded by the app's page (`src/HotDice.Shell/wwwroot/index.html`).

**A dependency to keep in view — account email in logs.** This inventory and the three store
declarations are written for the state **after** the account email address is removed from the
register and login log lines (`src/WebApp/Auth/RegisterEndpoint.cs`, `LoginEndpoint.cs`). The owner has
approved that removal and it is being made on branch `feature/341-privacy-support-pages`; **until that
change is merged, those endpoints still log the email on registration, login and every failed login,
and it reaches Application Insights.** The mobile app never calls those endpoints (it has no sign-in
screen), so the app-side answer "no email collected" is true before and after — but do not submit a
declaration, or publish the policy, before that change is on `main`. The answers stop being true the
day a sign-in screen ships in the shared UI: that change must add *Email address* (Google) and
*Contact Info → Email Address* (Apple), revisit "linked to the user", and bring the stores'
account-deletion requirements into force.

> If any change adds an SDK to the shell, a sign-in screen, the App Insights script to the app page,
> or a new permission, this table and the three declarations are wrong until updated. The feedback
> widget's rage-click detection (issue #277) already ships in the shared UI and is inert in the app
> only because the app's page does not load the `farkleRageClick` / `farkleTelemetry` helpers — it
> becomes live, and declarable, the day that page loads them.

## What is missing today

1. **There is no `/privacy` or `/support` page in the web app.** `src/HotDice.Ui/Pages/` has Home,
   About, Scoring, Release notes and the game page — plus two routable project-template leftovers,
   `/counter` and `/weather`, which should be removed before a store review sees them. The listing files already point at
   `https://hotdice.davidacm.dev/privacy` and `/support`
   (`assets/appstore/en-US/privacy_url.txt`, `support_url.txt`, `assets/play/en-US/privacy_url.txt`).
   Adding the two pages is UI work in `src/HotDice.Ui` and was outside issue #341's docs-and-assets
   lane; a separate change (branch `feature/341-privacy-support-pages`) is building them at those two
   routes on the web app's host. If the production host ever differs from `hotdice.davidacm.dev`,
   change the three `*_url.txt` files to match. Google additionally requires the policy to be reachable **inside
   the app** (a link is enough) — putting the pages in the shared UI satisfies that for web and
   mobile at once.
2. **A contact address.** The draft uses the placeholder `<SUPPORT_EMAIL>`. It must be an address the
   owner reads; it will be public. (Google also shows the developer account email on the listing.)
3. **The publisher's legal name** (the draft now names the operator, david-acm; `<LEGAL_NAME>` in
   `assets/appstore/en-US/copyright.txt`).
4. **The backend must stay up.** `infra/OPERATIONS.md` describes a scheduled provision/teardown of the
   workload resource group, and a teardown deletes the database. Separately, `hotdice.davidacm.dev`
   appears only as `DefaultBackendUrl` in the shell — no custom-domain binding for it was found in
   `infra/`, so whether that host survives a re-provision (which gives the app a new default address)
   is **not verified**. The app and all three listing URLs depend on it. A store reviewer or tester who opens
   the app while the backend is down sees an app that cannot start a game — the most likely cause of
   a rejection — and the privacy/support URLs go dark with it. Before submitting to either store,
   either disable the teardown schedule (`LIFECYCLE_ENABLED`) or host the two pages somewhere that
   survives it. ⚠️ **Owner decision.**

## Two decisions only the owner can make

Each has legal weight; neither is a fact that can be read from the code. **Both are now decided**
(#341): audience **A** and retention **A**, with diagnostics kept 90 days. The options are kept below
for the record and in case either decision is revisited — a change to either must change the page,
the store forms and (for diagnostics) the infrastructure together.

| Decision | Owner's answer | Where it is applied |
|---|---|---|
| Audience | **A. A general-audience game, not directed at children under 13** | `OwnerDetails.AudienceStatement`; Play target age groups 13+ (`play-content-rating.md`); Apple "Made for Kids" **No** (`app-store-privacy-and-age-rating.md`) |
| Game data and feedback retention | **A. Kept for as long as the service runs; nothing deletes them automatically today** (deletion by request) | `OwnerDetails.GameDataRetention`; `play-data-safety.md` point 4 |
| Telemetry and log retention | **90 days** | `OwnerDetails.TelemetryRetention`; `dataRetention: 90` on the Log Analytics workspace and `retentionInDays: 90` on Application Insights in `infra/modules/workload.bicep` |
| Operator | **david-acm** | `OwnerDetails.OperatorName`; `assets/legal/privacy-policy.md` |
| Hosting region | **Azure East US 2** (what is deployed: the `rg-hotdice-eus2-*` groups and the `*.eastus2.azurecontainerapps.io` host — see `infra/OPERATIONS.md`) | `OwnerDetails.HostingRegion` |

Still open (placeholders on the page and in the draft): the contact email, the governing
jurisdiction and the effective date.

**`<OWNER_DECISION_AUDIENCE>` — who the game is for.**

| Option | What the policy says | Consequences |
|---|---|---|
| A. Not directed at children under 13 | "not directed at children under 13; we do not knowingly collect personal information from them" | Play target audience 13+ only (`play-content-rating.md`). Listing art and copy must not appeal to young children, or Google can reject regardless. No obligation to build an age screen, but none exists either — a child can type a name and play |
| B. Includes children under 13 | A children's-privacy section describing parental rights | Google's Families Policy and Apple's Kids rules apply; US COPPA (and similar laws elsewhere) apply to the display name and feedback; a neutral age screen or parental-consent flow is likely needed. **Not built, not reviewed** — this is a product change, not a wording change |
| C. Adults only (18+) | "intended for adults" | Simplest legally; narrows the audience and should match the store age settings |

**`<OWNER_DECISION_RETENTION>` — how long data is kept.**

| Option | What the policy says | Consequences |
|---|---|---|
| A. No fixed period | "kept until we delete it; the database may be reset at any time" | True of today's infrastructure (nothing deletes streams; a teardown deletes everything). Some jurisdictions expect a stated period or criteria |
| B. A stated maximum (for example 12 months) | "deleted after N months" | Needs a deletion job that does not exist — a code change. On Google's form, automatic deletion within 90 days would also satisfy the deletion question by itself |
| C. Deleted when the game ends or shortly after | "deleted within N days of the game finishing" | Also needs code; the most privacy-protective |

Diagnostics retention is set explicitly to **90 days** on both the Log Analytics workspace and the
Application Insights component in `infra/modules/workload.bicep` (before #341 nothing was set, so the
AVM modules' default of 365 days applied). It takes effect on the next `CD - Infra Deploy` run, which
the owner approves; until then the deployed resources keep their old setting — check it in the Azure
portal after that deploy. Change the page and the template together.

Both decisions are rows in the owner sign-off record in [`store-readiness.md`](store-readiness.md).
The published privacy page takes its answers from `src/HotDice.Ui/Pages/Legal/OwnerDetails.cs`, so
the page and this draft are filled in together.

## Steps

1. Owner: ~~make the two decisions above~~ (done, #341), then read `assets/legal/privacy-policy.md`
   against the inventory. Fill in `<SUPPORT_EMAIL>` and `<EFFECTIVE_DATE>` (and in `OwnerDetails.cs`
   the contact email, jurisdiction and effective date). Change anything that is not true.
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
