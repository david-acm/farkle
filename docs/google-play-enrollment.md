# Google Play Console enrollment

Creates the Google Play developer account HotDice is published from. **Owner-only**: it needs a
payment card, a government ID and a personal Android device. Nothing in this runbook can be done by
CI or an agent.

| | |
|---|---|
| **Who** | The repository owner |
| **Cost** | US$25, one time, by credit or debit card (prepaid cards are refused) |
| **Lead time** | Identity verification: days. **Production access on a new personal account: at least 14 days of closed testing after everything else is ready** (see step 6). Start early. |
| **Console** | <https://play.google.com/console/signup> |

## Prerequisites

- A Google account you intend to keep for the life of the app, with 2-step verification on. Use an
  address you are happy to see in public: the **developer email is shown on the store listing**.
- A government-issued ID and a payment card, **both in your legal name**.
- A physical Android phone (the personal-account device check in step 4 cannot be done on an emulator).
- The naming decision in [`app-identity.md`](app-identity.md) — the developer name is shown under the app.

## Decide first: personal or organization account

| | Personal | Organization |
|---|---|---|
| Intended for | "a student, hobbyist, or semi-professional developer" | a registered legal entity |
| Extra requirement | Device verification; closed-test gate before production | A D-U-N-S number (free from Dun & Bradstreet, "can take 30 days or more") |
| Shown publicly | Legal name, country, developer email. Your **full address is shown only if the account monetizes** (paid apps or in-app purchases) or declares trader status. | Legal name, D-U-N-S number, legal address, developer email and phone |

**Recommendation for HotDice: personal.** It is a free hobby game with no monetization, so a personal
account keeps your home address off the listing and avoids the D-U-N-S wait. The price is the closed
test in step 6. Revisit only if a legal entity will own the app. ⚠️ **Owner decision** — record it in
the sign-off table in [`store-readiness.md`](store-readiness.md).

## Steps

1. Go to <https://play.google.com/console/signup>, sign in with the chosen Google account and pick
   **Personal** (or Organization, with the D-U-N-S number).
2. Enter the **developer name** (public — see `app-identity.md`), contact email and phone, and accept
   the Developer Distribution Agreement.
3. Pay the US$25 fee. It is **not refunded** if verification later fails, so use details that match
   your ID exactly.
4. Complete identity verification when prompted (ID upload; the legal name and address come from the
   linked Google payments profile). Then install the **Play Console mobile app** on your Android phone
   and verify the device — personal accounts "must verify access to an Android device using the Play
   Console mobile app" before publishing.
5. In **Users and permissions**, keep the owner as the only human user for now. The CI service account
   is added later by [`play-publisher-service-account.md`](play-publisher-service-account.md). Record
   who has access in `store-readiness.md`.
6. Plan the **production-access gate**. Personal accounts created after 13 November 2023 must run a
   **closed test with at least 12 testers who stay opted in for 14 consecutive days** before they can
   apply for production. A tester who opts out early does not count, and internal-track testers do not
   count. Recruit the 12 people now; the mechanics are in
   [`store-testing-tracks.md`](store-testing-tracks.md).
7. On the Play Console **Home** page, check for an **Android developer verification** task. The
   programme (verified identity plus package-name registration) began enforcement in some countries on
   30 September 2026 and expands globally in 2027; Play registers most Play-distributed apps
   automatically. Complete any task shown.

## Verify

- Play Console opens without a "verify your identity" banner, and **Create app** is enabled.
- **Manage account → Account details → Play developer profile** shows exactly the public details you expect.

## What depends on this

- [`play-app-signing.md`](play-app-signing.md), [`play-publisher-service-account.md`](play-publisher-service-account.md),
  [`play-data-safety.md`](play-data-safety.md), [`play-content-rating.md`](play-content-rating.md),
  [`store-testing-tracks.md`](store-testing-tracks.md) — none can start without the account.
- Issue #340 (CD to the Play internal track) and, through it, issue #345 (release-channel smoke).

## Sources

Checked 2026-12-12 from search excerpts of Google's official pages; the pages themselves could not be
opened from the authoring environment, so **re-read each number on the live page before paying**.

- Fee, account types, device verification: <https://support.google.com/googleplay/android-developer/answer/6112435>
- Verification and D-U-N-S: <https://support.google.com/googleplay/android-developer/answer/13628312>
- What is shown publicly: <https://support.google.com/googleplay/android-developer/answer/13634081>
- Closed-test requirement for new personal accounts: <https://support.google.com/googleplay/android-developer/answer/14151465>
- Android developer verification: <https://developer.android.com/developer-verification/guides>

Not confirmed: whether organization accounts are exempt from the closed-test requirement (widely
reported, but no official sentence was found), and the details of the trader-status declaration rollout.
