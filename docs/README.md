# Documentation index

`CLAUDE.md` at the repository root is the day-to-day reference. This folder holds the tours, the
decisions and the runbooks. Runbooks say who does the task, what must be true first, the steps, how
to check the result, and what depends on it.

## Start here

| Document | What it is |
|---|---|
| [`critter-stack-onboarding.md`](critter-stack-onboarding.md) | The tour: slice anatomy, the Marten + Wolverine mindset, adding a slice |
| [`decisions/`](decisions/) | Architecture decision records (0001–0011) |
| [`maintainability.md`](maintainability.md) | Maintainability notes |
| [`architecture-vs-ardalis-clean-architecture.md`](architecture-vs-ardalis-clean-architecture.md) | How this layout compares with the Clean Architecture template |
| [`lessons-learned.md`](lessons-learned.md) | Symptom → cause → lesson notes from deployment and debugging |

## Development runbooks

| Document | Use it when |
|---|---|
| [`remote-sessions.md`](remote-sessions.md) | Working in a cloud/remote container without the .NET SDK or a browser |
| [`api-client-generation.md`](api-client-generation.md) | An API contract changed and `swagger.json` + the Kiota client must be regenerated |
| [`load-testing.md`](load-testing.md) | Load or stress testing a deployment (NBomber, scenarios S1–S6); the **proposed** SLOs |
| [`../infra/OPERATIONS.md`](../infra/OPERATIONS.md) | Deploying, tearing down or diagnosing the Azure workload |

## Mobile

| Document | Use it when |
|---|---|
| [`mobile-strategy.md`](mobile-strategy.md) | You want the plan and the risks for the mobile app |
| [`mobile-practices-inventory.md`](mobile-practices-inventory.md) | You want to know which practice was ported from the reference app, and where |
| [`mobile-device-testing.md`](mobile-device-testing.md) | Running or debugging the on-device UI happy path |
| [`mobile-signing-secrets.md`](mobile-signing-secrets.md) | Creating or rotating the Android keystore and iOS certificate secrets |
| [`mobile-store-release.md`](mobile-store-release.md) | Releasing to TestFlight and the Play internal track; the owner checklist that turns the release pipeline on |

## Store publishing (issue #341)

Begin with **[`store-readiness.md`](store-readiness.md)** — it gives the order, the dependencies and
the owner sign-off record. The listing text and asset manifest live in [`../assets/`](../assets/README.md).

| Document | Console task |
|---|---|
| [`store-readiness.md`](store-readiness.md) | Order of operations, secret names, owner sign-off record |
| [`app-identity.md`](app-identity.md) | Bundle/application id, display name, name and trademark check |
| [`google-play-enrollment.md`](google-play-enrollment.md) | Google Play developer account |
| [`apple-developer-enrollment.md`](apple-developer-enrollment.md) | Apple Developer Program membership, EU trader status |
| [`play-app-signing.md`](play-app-signing.md) | Play App Signing, first manual upload, upload-key reset |
| [`play-publisher-service-account.md`](play-publisher-service-account.md) | Keyless CI identity for uploads to Google Play (Workload Identity Federation) |
| [`app-store-connect-api-key.md`](app-store-connect-api-key.md) | API key for CI uploads to TestFlight |
| [`privacy-policy-and-support.md`](privacy-policy-and-support.md) | Privacy policy and support URLs; **the data inventory** |
| [`play-data-safety.md`](play-data-safety.md) | ⚠️ Play Data safety declaration |
| [`play-content-rating.md`](play-content-rating.md) | ⚠️ Play content rating, target audience, other declarations |
| [`app-store-privacy-and-age-rating.md`](app-store-privacy-and-age-rating.md) | ⚠️ App Privacy label, age rating, App Review readiness |
| [`ios-privacy-manifest.md`](ios-privacy-manifest.md) | `PrivacyInfo.xcprivacy` |
| [`store-testing-tracks.md`](store-testing-tracks.md) | Listing drafts, Play internal/closed testing, TestFlight |

⚠️ marks a legal declaration: the runbook holds a proposed draft, and the owner signs off before anything is submitted.
