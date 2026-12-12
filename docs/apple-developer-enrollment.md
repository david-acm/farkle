# Apple Developer Program enrollment

Creates (or confirms) the Apple Developer Program membership HotDice is published from, and declares
the EU trader status Apple requires of every developer. **Owner-only.**

| | |
|---|---|
| **Who** | The repository owner |
| **Cost** | US$99 per membership year (local pricing varies), auto-renewing |
| **Lead time** | Individual: usually quick, but Apple publishes no figure — it only says to contact support if there is no confirmation within 24 hours of purchase. Organization: Apple verifies the entity *before* you can pay; allow weeks if a D-U-N-S number must be obtained. |
| **Console** | <https://developer.apple.com/programs/enroll/> |

## Step 0 — check whether a membership already exists

Issue #341 notes one "may already exist". Sign in at <https://developer.apple.com/account> and open
**Membership details**. If it shows an active Apple Developer Program membership with a Team ID,
skip to step 5. If the membership is tied to an employer's team, **do not publish HotDice from it** —
the seller name on the store would be that organization's.

## Prerequisites

- An Apple Account with **two-factor authentication** turned on.
- An iPhone or iPad with Face ID, Touch ID or a passcode (or an Apple-silicon / T2 Mac), with the
  **Apple Developer** app installed. Use the **same device for the whole enrollment**.
- A driver's licence or government-issued photo ID.
- The seller-name consequence understood (below) and the decision in [`app-identity.md`](app-identity.md).

## Decide first: individual or organization

| | Individual | Organization |
|---|---|---|
| Seller name on the App Store | **Your legal name** — "Your name will be displayed as the seller name of your apps". Aliases and company names "will cause a delay". | The legal entity name |
| Extra requirements | None | A legal entity (no DBAs or trade names), a D-U-N-S number, an email on the organization's domain, a public website, and authority to bind the entity |
| Team members | Only you | Can add people with roles |

**Recommendation for HotDice: individual**, for the same reason as on Google Play — it is a free hobby
game. The trade-off is that your legal name is the public seller name. ⚠️ **Owner decision** — record
it in [`store-readiness.md`](store-readiness.md).

## Steps

1. Open the **Apple Developer** app → Account → **Enroll Now**.
2. Enter your legal name and address exactly as on your ID, then scan the ID when prompted.
3. Choose **Individual** (or Organization, and supply the D-U-N-S number and entity details; Apple
   will contact you to verify before purchase).
4. Review, accept the licence agreement and buy the membership (an auto-renewing subscription).
5. In <https://appstoreconnect.apple.com> → **Business** (Agreements), accept any pending agreement.
   The free-apps agreement is enough for HotDice; no banking or tax forms are needed while the app
   is free with no purchases.
6. **Declare EU Digital Services Act trader status** (App Store Connect → **Business** → your legal
   entity → Compliance). Apple requires the declaration "even if you don't distribute apps in the EU",
   and apps without one were removed from the EU storefronts from 17 February 2025.
   - A free hobby game with no monetization is plausibly a **non-trader** — then EU users are told
     consumer-protection rights do not apply, and no contact details are published.
   - If you declare **trader**, an address or P.O. box, phone number and email are **shown on the
     product page** in the 27 EU storefronts.

   ⚠️ This is a legal self-assessment. **Owner decision and sign-off**; this runbook does not decide it.
7. Record the **Team ID** (Membership details). It is not a secret; the signing and API-key runbooks need it.
8. **Register the bundle id** — after confirming it in [`app-identity.md`](app-identity.md), because it
   is permanent. <https://developer.apple.com/account> → **Certificates, Identifiers & Profiles →
   Identifiers → +** → App IDs → App → explicit bundle id **`com.davidacm.hotdice`**. No capabilities
   are needed. The provisioning profile in `mobile-signing-secrets.md` cannot be created until this exists.

## Verify

- <https://developer.apple.com/account> shows an active membership with a renewal date.
- App Store Connect opens and **Apps → +** offers **New App**.
- `com.davidacm.hotdice` is listed under Identifiers.
- The trader-status banner in App Store Connect is gone.

## What depends on this

- The iOS distribution certificate and provisioning profile in [`mobile-signing-secrets.md`](mobile-signing-secrets.md).
- [`app-store-connect-api-key.md`](app-store-connect-api-key.md), [`app-store-privacy-and-age-rating.md`](app-store-privacy-and-age-rating.md),
  [`store-testing-tracks.md`](store-testing-tracks.md).
- Issue #340 (CD to TestFlight) and the iOS half of issue #339 (on-device gate, when it needs a signed build).

## Sources

Fetched from Apple's official pages on 2026-12-12.

- Fee and enrollment: <https://developer.apple.com/programs/enroll/>
- Identity verification in the Apple Developer app: <https://developer.apple.com/support/app-account/>
- Timing ("within 24 hours … contact us"): <https://developer.apple.com/support/enrollment/>
- DSA trader status: <https://developer.apple.com/help/app-store-connect/manage-compliance-information/manage-european-union-digital-services-act-trader-requirements/>

Not confirmed: a typical processing time (Apple states none), and the exact App Store Connect menu
labels for the agreement and compliance screens, which Apple renames from time to time.
