# App identity — identifiers and name

The values that are **permanent once the first build is uploaded** to either store. Decide them here,
once, before any console work.

| | |
|---|---|
| **Who** | The repository owner decides; the values already in the repo are the proposal |
| **Cost** | None (a trademark search is free) |
| **Lead time** | An hour of searching |

## The decision

| Item | Value | Where it lives | Can it change later? |
|---|---|---|---|
| Android application id | `com.davidacm.hotdice` | `<ApplicationId>` in `src/HotDice.Shell/HotDice.Shell.csproj` | **No** — a new id is a new app with no users or reviews |
| iOS bundle id | `com.davidacm.hotdice` | same property | **No** |
| Display name on the device | `HotDice` | `<ApplicationTitle>` in the same file | Yes, with an app update |
| Store listing title | `HotDice: Multiplayer Dice Game` | `assets/play/en-US/title.txt`, `assets/appstore/en-US/name.txt` | Yes (Apple: only with a new version) |
| Backend host | `hotdice.davidacm.dev` | `DefaultBackendUrl` in `src/HotDice.Shell/MauiProgram.cs` | Yes, with an app update |

`tests/scripts/store-assets.test.sh` fails if `assets/manifest.json` and the shell project disagree
about the id or the display name.

### Why `com.davidacm.hotdice` and not `dev.davidacm.hotdice`

The owner's domain is `davidacm.dev`, so the strict reverse-DNS form would be `dev.davidacm.hotdice`.
Neither store checks an identifier against domain ownership — it only has to be unique — and
`com.davidacm.hotdice` is already used by the shell project, the signing runbook
(`mobile-signing-secrets.md`) and the device tests (`mobile-device-testing.md`). The proposal is to
**keep it**. ⚠️ **Owner decision, and the last chance to change it**: confirm before the first upload
in [`play-app-signing.md`](play-app-signing.md) step 4 or the bundle-id registration in
[`apple-developer-enrollment.md`](apple-developer-enrollment.md) step 8.

## Name check — do this before creating either listing

This repository cannot run these searches for you (they need a browser and judgement), and nothing
below is legal advice.

1. **Store availability.**
   - App Store: names must be unique. Creating the app record (testing-tracks step A1) fails with "name
     already in use" if `HotDice: Multiplayer Dice Game` is taken; have a fallback ready (for example
     `HotDice – Dice With Friends`). Also search the App Store for "HotDice" / "Hot Dice" and note
     look-alikes.
   - Google Play: titles need not be unique, but search for "HotDice" / "Hot Dice" and avoid a title
     and icon that could be mistaken for an existing game (Play's impersonation policy).
2. **Trademarks.** Search the USPTO trademark database (<https://tmsearch.uspto.gov>) and EUIPO's
   eSearch for **HOT DICE** in class 9 (software) and class 28 (games). "Hot dice" is also a common
   term in this family of dice games for scoring with all six dice, which helps descriptively but
   does not rule out someone holding a mark.
3. **"Farkle".** The repository and the game's history use this name, and it is **widely reported to
   be a registered trademark for dice games held by a toy company**. This was not verified here —
   check it in the same USPTO search. Until the owner has checked and decided otherwise, the listing
   copy **does not use the word**: the game is described by genre ("push-your-luck dice game"), and
   `tests/scripts/store-assets.test.sh` fails if "Farkle" appears in any store text. Both stores also
   forbid other parties' trademarks in keywords and titles.
4. **The name is still visible inside the app.** `src/HotDice.Ui/Pages/About.razor` shows the link
   text `github.com/david-acm/farkle` (and still describes the backend as EventStoreDB, which is
   stale). Keeping the word out of the store listing does not keep it out of the product a reviewer
   opens. ⚠️ Owner decision: accept a repository URL as incidental, or change the About page / rename
   the repository.
5. **Keywords.** `assets/appstore/en-US/keywords.txt` contains the folk names `zilch`, `greedy` and
   `10000`. Check those three in the same trademark search and delete any that return a live mark in
   class 9 or 28.

Record the outcome (date, what was searched, the decision) in the sign-off table in
[`store-readiness.md`](store-readiness.md).

## What depends on this

- Every other runbook. In particular the identifiers are baked into the provisioning profile
  (`mobile-signing-secrets.md`), the Play app record (`play-app-signing.md`), the registered App ID
  (`apple-developer-enrollment.md`) and the App Store app record (`store-testing-tracks.md`).
- `UITEST_BUNDLE_ID` in `mobile-device-testing.md`.
