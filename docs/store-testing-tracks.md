# Testing tracks — Play internal/closed testing and TestFlight

Sets up the places builds land before the public store: the **Google Play internal testing track**
with its tester list, the **closed test** that unlocks production on a new personal Play account, and
the **TestFlight internal group**. It also covers creating the two app records and saving the listing
drafts, because those are the same console sessions.

| | |
|---|---|
| **Who** | Owner (consoles, tester recruitment) |
| **Cost** | None |
| **Lead time** | Internal tracks: same day. **Play closed test: 14 consecutive days with 12 opted-in testers** before production access can even be requested. External TestFlight: the first build needs Beta App Review. |

## Prerequisites

- Both accounts active — [`google-play-enrollment.md`](google-play-enrollment.md), [`apple-developer-enrollment.md`](apple-developer-enrollment.md).
- Identity confirmed — [`app-identity.md`](app-identity.md).
- Signed artifacts from `CD - Mobile Device Builds`: `hotdice-android-<version>` (`.aab`) and
  `hotdice-ios-<version>` (`.ipa` — the iOS job publishes one **only when the signing secrets are
  set**), which need the secrets in [`mobile-signing-secrets.md`](mobile-signing-secrets.md).
- The **backend is running and will stay running** for as long as testers or reviewers have the build
  (see "What is missing today" in [`privacy-policy-and-support.md`](privacy-policy-and-support.md)).
- A list of tester email addresses. **Keep the list out of the repository** — it is personal data.
  Play testers need Google accounts; TestFlight internal testers must be App Store Connect users.

## Part G — Google Play

### G1. Create the app and make the first upload

Follow [`play-app-signing.md`](play-app-signing.md) steps 1–5. That creates the app record, enrols in
Play App Signing and puts the first bundle on the internal track.

### G2. Save the store listing draft

**Grow users → Store presence → Main store listing.** Paste from `assets/play/en-US/`:

| Console field | File | Limit |
|---|---|---|
| App name | `title.txt` | 30 |
| Short description | `short_description.txt` | 80 |
| Full description | `full_description.txt` | 4,000 |

Upload the graphics listed in `assets/manifest.json` when they exist (icon, feature graphic,
screenshots — placeholders today, see [`../assets/README.md`](../assets/README.md)). Under **Store
settings** set category **Game → Board** (or **Casual**; ⚠️ owner's choice — avoid **Casino**, which
signals gambling content), and the contact email. **Save**; a draft does not need the graphics yet.

### G3. Internal testing

1. **Test and release → Testing → Internal testing → Testers** → create an email list (up to **100**
   testers per app).
2. Copy the **opt-in link** and send it yourself — Google does not email it. Testers must open it and
   accept before the app appears for them.
3. Roll out the release. Later builds reach testers "within minutes" without review; **the very first
   release of a new app is reviewed** even on the internal track, so allow for that once.

### G4. Closed test — the gate to production (new personal accounts)

1. **Testing → Closed testing** → create a track, add an email list or a Google Group with **at
   least 12 testers**. Internal testers of the same app do **not** count and cannot also join the
   closed track — use different accounts, or move people.
2. Complete every **App content** declaration first — [`play-data-safety.md`](play-data-safety.md)
   and [`play-content-rating.md`](play-content-rating.md) (after owner sign-off). Closed-test
   releases are reviewed.
3. Roll out. The 14 days are counted while **12 testers remain opted in continuously**; a tester who
   leaves early stops counting. Check the count on the Play Console dashboard weekly.
4. After 14 days, **Apply for production access** from the dashboard and answer Google's questions
   about the test (who tested, what feedback you got, what you changed).

Promotion to production itself is deliberately a human action in the console — the CI identity
is not granted it ([`play-publisher-service-account.md`](play-publisher-service-account.md)).

### Platform requirement to keep in view

New apps and updates must **target Android 16 (API 36)** (in force since 31 August 2026; API 37
follows in August 2027), and from 1 February 2027 updates must support **16 KB memory page sizes**.
The shell builds as `net10.0-android`. ⚠️ Not verified here: confirm the first uploaded bundle's
target API in **App bundle explorer**, and heed any 16 KB warning the console shows for it.

## Part A — Apple

### A1. Create the app record

The bundle id `com.davidacm.hotdice` was registered in
[`apple-developer-enrollment.md`](apple-developer-enrollment.md) step 8.

1. App Store Connect → **Apps → + → New App**: platform iOS, name from `assets/appstore/en-US/name.txt`
   (must be unique on the App Store — if it is taken, see `app-identity.md`), primary language English
   (U.S.), that bundle id, SKU `hotdice-ios`, full user access.

### A2. Save the listing draft

Paste from `assets/appstore/en-US/`:

| Console field | File | Limit |
|---|---|---|
| Name | `name.txt` | 30 characters |
| Subtitle | `subtitle.txt` | 30 characters |
| Promotional text | `promotional_text.txt` | 170 characters |
| Description | `description.txt` | 4,000 characters |
| Keywords | `keywords.txt` | 100 **bytes**, comma-separated |
| Support URL (required) | `support_url.txt` | — |
| Marketing URL (optional) | `marketing_url.txt` | — |
| Privacy Policy URL (required) | `privacy_url.txt` | — |
| Copyright (required) | `copyright.txt` | Apple adds the © symbol |
| What's New | `release_notes.txt` | 4,000 — not shown for the first version; needed from the second |

Category: **Games**, with up to two subcategories — proposed **Board** and **Family** (⚠️ owner's
choice from the list the console offers; avoid **Casino**). Pricing: Free. **Save**.

Screenshots are needed only when submitting for review, not for TestFlight. Because
`Info.plist` declares both iPhone and iPad (`UIDeviceFamily` 1 and 2), **iPad 13-inch screenshots are
mandatory** at that point — or iPad support is removed from the shell first (⚠️ owner decision; see
`assets/README.md`).

### A3. TestFlight internal group

1. App Store Connect → **Users and Access** → invite each internal tester as a user (any role; up to
   **100** internal testers).
2. HotDice → **TestFlight → Internal Testing → +** → group `HotDice internal`, enable automatic
   distribution, add the users.
3. **TestFlight → Test Information**: fill in **Beta App Description** (required) and **Feedback
   Email**. Suggested description: *"Real-time multiplayer dice game. Start a game, share the code,
   roll. Please report anything that looks wrong on your device with the feedback button."*
4. Upload the first build — with an approved `CD - Mobile Store Release` run
   ([`mobile-store-release.md`](mobile-store-release.md)), or by hand with **Transporter** on a Mac.
   The export-compliance question is answered in the app's `Info.plist` (the app uses only the
   system's HTTPS); see
   [`app-store-privacy-and-age-rating.md`](app-store-privacy-and-age-rating.md), section 3).
5. Builds stay testable for **90 days**.

### A4. External testers (optional, later)

Up to 10,000 testers by email or public link; the **first** build sent to an external group goes
through Beta App Review, so the App Privacy answers and a working backend must be in place first.

## Verify

- A tester who is not the owner installs the app from the Play opt-in link, and another from the
  TestFlight app, and each completes one game against the production backend.
- Play Console shows the store listing as a saved draft; App Store Connect shows the version
  metadata saved ("Prepare for Submission").

## What depends on this

- Issue #340 automates the uploads in G3 and A3 step 4 (and needs the first manual Play upload from G1).
- Issue #345 (release-channel smoke) checks that a promoted build is available and launches.
- Production release on Play needs G4 complete.

## Sources

Google — checked 2026-12-12 from search excerpts of official pages (not full-page reads):
internal/closed testing <https://support.google.com/googleplay/android-developer/answer/9845334>,
production-access requirement <https://support.google.com/googleplay/android-developer/answer/14151465>,
target API level <https://developer.android.com/google/play/requirements/target-sdk>,
listing text limits <https://support.google.com/googleplay/android-developer/answer/9859152>.

Apple — fetched 2026-12-12: TestFlight overview <https://developer.apple.com/help/app-store-connect/test-a-beta-version/testflight-overview/>,
internal testers <https://developer.apple.com/help/app-store-connect/test-a-beta-version/add-internal-testers/>,
test information <https://developer.apple.com/help/app-store-connect/test-a-beta-version/provide-test-information/>,
metadata limits <https://developer.apple.com/help/app-store-connect/reference/platform-version-information/>,
categories <https://developer.apple.com/app-store/categories/>.

Not confirmed: the full list of Games subcategories either console currently offers (hence "owner's
choice from the list"), an explicit Apple statement that internal TestFlight builds skip review, and
the exact Play Console menu labels, which Google reorganizes periodically.
