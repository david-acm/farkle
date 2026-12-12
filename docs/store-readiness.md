# Store readiness — the order of operations

The one page to start from. It sequences every console-side task for getting HotDice onto the App
Store and Google Play (issue #341), says which need the owner, and holds the **owner sign-off record**
for the legal declarations.

HotDice is a **free, public, consumer game** — no ads, no purchases, no accounts. The runbook *shapes*
were ported from a private enterprise app (see [`mobile-practices-inventory.md`](mobile-practices-inventory.md),
"Store & compliance"); every answer in them was rewritten for a public listing.

## Who can do what

| Can be done in a pull request | Only the owner can do |
|---|---|
| Runbooks, listing copy, the asset manifest, the privacy-policy text | Paying for and verifying the two developer accounts |
| The `/privacy` and `/support` pages (a follow-up PR) | Creating keys and storing them as GitHub secrets |
| The privacy-manifest file and `Info.plist` keys | Answering and submitting legal declarations (data safety, ratings, trader status) |
| Screenshots captured by the device evidence loop | Final icon and feature-graphic art; recruiting testers |

Agents and contributors **never** see, create or store signing material, service-account keys or API
keys, and never submit a declaration.

## The sequence

Lead times are why the order matters: start the ⏳ items first.

| # | Task | Runbook | Owner-only? | Blocks |
|---|---|---|---|---|
| 1 | Confirm identifiers and run the name/trademark check | [`app-identity.md`](app-identity.md) | Decision | Everything (identifiers are permanent) |
| 2 | ⏳ Enrol in Google Play (US$25) | [`google-play-enrollment.md`](google-play-enrollment.md) | Yes | 5, 6, 9, 10, 12 |
| 3 | ⏳ Enrol in / confirm the Apple Developer Program (US$99/yr) and declare EU trader status | [`apple-developer-enrollment.md`](apple-developer-enrollment.md) | Yes | 4, 7, 11, 12 |
| 4 | Create signing material and store it as secrets | [`mobile-signing-secrets.md`](mobile-signing-secrets.md) | Yes | Signed builds → 5, 12 |
| 5 | Create the Play app, enrol in Play App Signing, first manual upload | [`play-app-signing.md`](play-app-signing.md) | Yes | 6, issue #340 |
| 6 | Create the Play publisher service account → secret | [`play-publisher-service-account.md`](play-publisher-service-account.md) | Yes | Issue #340 |
| 7 | Create the App Store Connect API key → secrets | [`app-store-connect-api-key.md`](app-store-connect-api-key.md) | Yes | Issue #340 |
| 8 | Publish the privacy policy and support page; settle backend availability | [`privacy-policy-and-support.md`](privacy-policy-and-support.md) | Sign-off + a PR | 9, 10, 11, any review |
| 9 | ⚠️ Play Data safety | [`play-data-safety.md`](play-data-safety.md) | Yes, with sign-off | Closed test, production |
| 10 | ⚠️ Play content rating, target audience, other declarations | [`play-content-rating.md`](play-content-rating.md) | Yes, with sign-off | Closed test, production |
| 11 | ⚠️ App Privacy label, age rating; complete the privacy manifest | [`app-store-privacy-and-age-rating.md`](app-store-privacy-and-age-rating.md), [`ios-privacy-manifest.md`](ios-privacy-manifest.md) | Yes, with sign-off (+ a PR for the manifest) | External TestFlight, App Review |
| 12 | Listing drafts, internal tracks, ⏳ the 14-day Play closed test | [`store-testing-tracks.md`](store-testing-tracks.md) | Yes | Production |
| 13 | Final art and screenshots into `assets/` | [`../assets/README.md`](../assets/README.md) | Art: yes. Screenshots: device loop | Submitting for review |

```mermaid
flowchart LR
  ID[1 App identity] --> GP[2 Play enrollment]
  ID --> AP[3 Apple enrollment]
  AP --> SIGN[4 Signing secrets]
  GP --> SIGN
  SIGN --> PAS[5 Play App Signing + first upload]
  PAS --> SA[6 Play service account]
  AP --> KEY[7 App Store Connect API key]
  SA --> CD[Issue 340: CD to stores]
  KEY --> CD
  PP[8 Privacy policy + support pages] --> DS[9 Data safety]
  PP --> CR[10 Content rating]
  PP --> APL[11 App Privacy + age rating + manifest]
  PAS --> TT[12 Listing drafts + testing tracks]
  AP --> TT
  DS --> CT[Closed test, 14 days]
  CR --> CT
  TT --> CT
  CT --> PROD[Play production]
  APL --> REV[App Review]
  ART[13 Final art + screenshots] --> PROD
  ART --> REV
```

**One afternoon** covers 1–7 and the drafts in 12, provided the two enrollments have already cleared.
The declarations (9–11) are another sitting, after the privacy pages are live.

## GitHub secrets these runbooks create

Names only — values live in GitHub's encrypted store and the owner's password manager.

| Secret | Created by | Consumed by |
|---|---|---|
| `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD` | `mobile-signing-secrets.md` | `mobile-android-build.yml` (exists) |
| `IOS_DIST_CERT_P12_BASE64`, `IOS_DIST_CERT_PASSWORD`, `IOS_PROVISIONING_PROFILE_BASE64` | `mobile-signing-secrets.md` | `mobile-ios-build.yml` (exists) |
| `PLAY_SERVICE_ACCOUNT_JSON` | `play-publisher-service-account.md` | Issue #340's release workflow (not yet written — name proposed here) |
| `APP_STORE_CONNECT_KEY_ID`, `APP_STORE_CONNECT_ISSUER_ID`, `APP_STORE_CONNECT_PRIVATE_KEY` | `app-store-connect-api-key.md` | Issue #340's release workflow (not yet written — names proposed here) |

## Owner sign-off record

Fill this in **by editing this file in a PR** as each item is decided. A row without a date is not
signed off, and the corresponding form must not be submitted. Record the decision, not the personal
details behind it.

| Item | Runbook | Decision / what was reviewed | Signed off by | Date |
|---|---|---|---|---|
| Identifiers `com.davidacm.hotdice` confirmed | `app-identity.md` | | | |
| Name and trademark check (HotDice; "Farkle" not used; keyword folk names) | `app-identity.md` | | | |
| Play account type (personal / organization) | `google-play-enrollment.md` | | | |
| Apple account type; seller name accepted as public | `apple-developer-enrollment.md` | | | |
| EU DSA trader status | `apple-developer-enrollment.md` | | | |
| Who holds console access (people and service identities) | both enrollment runbooks | | | |
| Privacy policy text and contact address | `privacy-policy-and-support.md` | | | |
| Backend stays up during testing and review | `privacy-policy-and-support.md` | | | |
| ⚠️ Play Data safety answers | `play-data-safety.md` | | | |
| ⚠️ Play content rating, target audience, declarations | `play-content-rating.md` | | | |
| ⚠️ App Privacy label and age rating | `app-store-privacy-and-age-rating.md` | | | |
| iPad support kept (screenshots required) or removed | `store-testing-tracks.md`, `assets/README.md` | | | |
| Final icon and feature graphic approved | `assets/README.md` | | | |

## How current is this

Store rules change several times a year. Each runbook ends with a **Sources** section saying what was
checked on 2026-12-12 and how. Apple's pages were fetched directly; Google's help pages could not be
opened from the authoring environment and were checked through search excerpts of the official pages,
so **re-read the linked page before relying on any Google number**. Anything that could not be
confirmed is listed under "Not confirmed" in that runbook rather than stated as fact.
