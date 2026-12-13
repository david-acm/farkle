# App Store — App Privacy label, age rating and review readiness

> ⚠️ **Legal declarations made in the owner's name.** The answers below are a **proposed draft**
> derived from the code. The owner reviews, corrects and signs off before publishing them. An agent or
> contributor must never submit these forms.

| | |
|---|---|
| **Who** | Owner |
| **Cost** | None |
| **Lead time** | 45 minutes once the privacy and support pages are live |
| **Console** | App Store Connect → Apps → HotDice → **App Privacy**, and **App Information → Age Rating** |

## Prerequisites

- The app record exists — [`store-testing-tracks.md`](store-testing-tracks.md), step A1.
- The data inventory in [`privacy-policy-and-support.md`](privacy-policy-and-support.md) is current for
  the build being submitted, and the privacy and support URLs are live.
- [`ios-privacy-manifest.md`](ios-privacy-manifest.md) has been followed for the same build — the label
  and the manifest must describe the same collection.

## 1. App Privacy ("nutrition label")

Apple's definition: **collect** means "transmitting data off the device in a way that allows you
and/or your third-party partners to access it for a period longer than what is necessary to service
the transmitted request in real time". HotDice's server stores what it receives, so it collects.

**Privacy Policy URL (required):** `https://hotdice.davidacm.dev/privacy`
(`assets/appstore/en-US/privacy_url.txt`).

**"Do you or your third-party partners collect data from this app?" → Yes.**

| Data type | Collected | Purposes | Linked to the user? | Used for tracking? | Basis |
|---|---|---|---|---|---|
| Identifiers → **User ID** ("screen name, handle…") | Yes | App Functionality | **No** ⚠️ | No | The typed display name, stored with the game and shown to its players; not sent to analytics or diagnostics. There is no account, device id or contact detail to tie it to a person |
| User Content → **Gameplay Content** | Yes | App Functionality | No | No | Rolls, keeps, scores — stored as the game's history |
| User Content → **Other User Content** | Yes | Analytics | No ⚠️ | No | The optional feedback message, sent with the route, game code, seat number and game stage (after pull request #401). Apple's optional-disclosure exemption does **not** apply: one of its conditions is that the user's name is prominently displayed in the submission form, and the feedback form shows none — so it is declared. ⚠️ "Linked" follows the same judgement as User ID below: the seat number ties feedback to a display name within one game, not to an account or device |
| Identifiers → **Device ID** | ⚠️ Owner to decide — proposed **Yes**, Analytics, not linked | | | No | The random feedback session id is an app-generated, install-scoped identifier. Apple's "Device ID" is described as a device-level ID; this is weaker than that, so declaring it is the cautious choice |
| Usage Data → **Product Interaction** | Yes | Analytics | No | No | Each game action is a request, and request diagnostics record it (issue #242 will add per-event usage telemetry, without display names) |
| Diagnostics → **Other Diagnostic Data** | Yes | Analytics | No | No | Server-side request telemetry |
| Location → **Coarse Location** | ⚠️ Owner to decide — proposed **Yes**, Analytics, not linked | | | No | City/country estimated from the request IP by the diagnostics service. Same judgement as on Google Play — answer both stores the same way |

**Not collected:** Contact Info (name, email, phone, address), Health & Fitness, Financial Info,
Precise Location, Sensitive Info, Contacts, Photos/Videos/Audio, Browsing History, Search History,
Purchases, Crash Data and Performance Data (no client SDK in the app), Advertising Data.

**Tracking: No.** Nothing is linked with third-party data for advertising or shared with a data broker.
This must match `NSPrivacyTracking = false` in the privacy manifest.

### ⚠️ Points that need the owner's judgement

1. **"Linked to the user"** — Apple counts data as linked if it is tied to identity "via their
   account, device, or other details". Proposed *not linked*, because there is no account and no
   device identifier. A player who types their real full name as a display name makes that one field
   identifying; the privacy policy asks people not to. If you are uncomfortable, mark User ID as linked.
2. **User ID vs Contact Info → Name.** Google's form calls a nickname "Name"; Apple's "Name" is
   "first or last name" and its "User ID" covers "screen name, handle". Proposed: User ID on Apple,
   Name on Google — same fact, each store's own vocabulary.
3. **Device ID** and **Coarse Location**, as flagged in the table.

## 2. Age rating

Apple's current system has the tiers **4+, 9+, 13+, 16+ and 18+**. The questionnaire asks about in-app
controls, then capabilities, then content descriptors with a frequency.

| Question | Proposed answer | Why |
|---|---|---|
| Parental controls / Age assurance | **No** | None built |
| Unrestricted web access | **No** | External links open in Safari, not an in-app browser |
| **User-generated content** ("broad distribution of content created by users") | ⚠️ **Owner to re-decide** (was **No**) | A typed display name is shown in one game, to its players and to anyone else who has that game's six-digit code. Since #391 it is **also** listed publicly: the game history (`/history`, `GET /api/games/history`, no login) shows every finished game's display names and scores to anyone and can be searched by name. The earlier reasoning ("no feed, profile, search or other broad distribution") no longer holds. See guideline 1.2 below |
| Social media | **No** | |
| **Messaging and chat** | **No** | There is no way to send text to another player |
| Shared location | **No** | |
| Advertising | **No** | |
| Gambling (real money or exchangeable currency) | **None** | |
| **Simulated gambling** ("betting or wagering without using real money") | **None** | There is no betting or wagering of any kind — players roll for points. Answering otherwise would mis-rate the app (and force R18+ in Australia) |
| **Contests** (players "compete with one another for rankings, rewards, or the achievement of personal goals") | ⚠️ Owner to decide — proposed **Infrequent/Mild** | Players do compete for the win within a game, but there are no rankings, leaderboards or rewards. "None" is defensible; "Infrequent" is the cautious reading. **Both produce 4+** |
| Loot boxes | **None** | |
| Profanity, horror, alcohol/tobacco/drugs, medical, sexual content, violence, weapons | **None** | |
| Made for Kids | **No** — the owner decided HotDice is a general-audience game not directed at children under 13 (#341); revisit only if that changes | Selecting it is hard to undo and brings the Kids Category rules |

Expected result: **4+**.

## 3. Review-readiness checks that are not forms

These are the App Review guidelines most likely to matter for a WebView-hosted multiplayer game.
None can be settled in a console; each is a thing to check on a real device before submitting.

| Guideline | Risk for HotDice | What to do |
|---|---|---|
| **2.1 App completeness** | The reviewer opens the app while the backend is down (the workload has a teardown schedule — see `privacy-policy-and-support.md`, "What is missing today") and sees a game that cannot start | Keep the backend up for the whole review window. In **App Review notes** write: *"Multiplayer dice game, no login. On the home screen type any name, tap **Start New Game**, then tap **Start the game** in the lobby — one player is enough to play a full game. To see multiplayer, join the shown six-digit game code from a second device."* |
| **4.2 Minimum functionality** — an app must be more than "a repackaged website" | The UI is the same Blazor UI as the website, hosted in a WebView | The app is a real-time multiplayer game with native lifecycle handling (background disconnect, foreground resync — ADR 0010), not a wrapped page. Make sure nothing in the app looks like a browser: no visible URL, no blank or loading-only screen at launch, correct safe-area insets. The device happy path (`mobile-device-testing.md`) is the proof of cold launch |
| **2.1 / 4.2 — broken controls in the app** | In the lobby, the **Share** button and the **QR code** do not work inside the app today: the share helper (`window.farkleShare`) is defined only in the website's host page (`src/WebApp/Components/App.razor`) and the app's page (`src/HotDice.Shell/wwwroot/index.html`) does not load it, and the QR code is built from the page's own address (`Nav.BaseUri` in `Lobby.razor`), which inside the app is an internal WebView origin rather than the public site | A visibly dead button is exactly what a reviewer reports. **Fix in the shell before submitting for review** (a code change, outside issue #341). Joining by typing the game code works and is what the reviewer note describes |
| **4.3 Spam** — apps "indistinguishable from what's already widely available" | Dice games are numerous | The listing should lead with what is different: live multiplayer by game code, no account, no ads |
| **1.2 User-generated content** — apps with UGC need filtering, reporting, blocking and published contact info | Display names are free text shown to other players. A game is **not private**: the code is six random digits and reading a game needs no login, so anyone who has or guesses a code can see its names. Since #391, every finished game's names are also in a public, name-searchable history | Proposed position: a short display name scoped to a single game, with no feed or profile, is not what 1.2 is aimed at — but this is an argument, not a certainty. If App Review disagrees, the fix is code (a name filter and a report path), tracked as a new issue. Publishing the support contact (the `/support` page) is needed either way |
| **5.1.1(v) Account deletion** | Applies only "if your app supports account creation" | Not applicable — no account. The guideline also says to let people use the app without a login when accounts are not essential, which HotDice does |
| **5.3 Gaming, gambling and lotteries** | Regulates sweepstakes, contests with prizes and real-money gaming | Not applicable — no money, prizes or wagering |
| **Export compliance** | App Store Connect asks the encryption questionnaire on every upload unless the app answers it, which would stall an unattended CI upload | **Answered in the app:** `src/HotDice.Shell/Platforms/iOS/Info.plist` sets `ITSAppUsesNonExemptEncryption` to `false`, and a guard test fails if the key goes missing. The answer is true because HotDice contains no encryption of its own — its only cryptography is the operating system's HTTPS/TLS for calls to the backend, which Apple describes as typically exempt. If the app ever ships its own cryptography, the key must change. (Apple notes a year-end self-classification report to the US government *may* still be required of some developers — owner to check once.) Details: [`mobile-store-release.md`](mobile-store-release.md), checklist item 6 |
| **Build toolchain** | Since 28 April 2026 uploads must be "built with Xcode 26 or later using an SDK for iOS 26". From April 2027: the iOS 27 SDK, targeting iOS 15 or later | The shell already targets iOS 15.0. Check the `macos-*` runner image and Xcode version used by `mobile-ios-build.yml` before the first upload, and again before April 2027 |

## Steps

1. Enter the App Privacy answers; **do not press Publish**.
2. Enter the age-rating answers and confirm the computed rating is 4+.
3. **Stop.** Fill in the sign-off row in [`store-readiness.md`](store-readiness.md).
4. After sign-off, publish the privacy answers. (They can be edited later without a new build.)

## When to redo this

Any change to the data inventory; adding chat, accounts, ads, purchases or a ranking/leaderboard.

## What depends on this

- Submitting for App Review, and adding **external** TestFlight testers
  ([`store-testing-tracks.md`](store-testing-tracks.md)). Internal TestFlight does not need it.

## Sources

Fetched from Apple's official pages on 2026-12-12.

- App privacy details (definitions, data types, optional disclosure): <https://developer.apple.com/app-store/app-privacy-details/>
- Age ratings — values and definitions: <https://developer.apple.com/help/app-store-connect/reference/age-ratings-values-and-definitions/>
- Setting an age rating: <https://developer.apple.com/help/app-store-connect/manage-app-information/set-an-app-age-rating/>
- App Review Guidelines (1.2, 2.1, 4.2, 4.3, 5.1.1(v), 5.3): <https://developer.apple.com/app-store/review/guidelines/>
- Export compliance: <https://developer.apple.com/documentation/bundleresources/information-property-list/itsappusesnonexemptencryption>, <https://developer.apple.com/documentation/security/complying-with-encryption-export-regulations>
- Upcoming SDK requirements: <https://developer.apple.com/news/upcoming-requirements/>

Not confirmed: how App Review actually classifies a typed display name under guideline 1.2, and the
"Contests" reading — both are judgement calls flagged above, not facts.
