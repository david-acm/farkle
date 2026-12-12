# App Store Connect API key

The credential the release workflow (issue #340) uses to upload the `.ipa` to TestFlight. It replaces
an Apple Account password and app-specific passwords in CI.

| | |
|---|---|
| **Who** | The repository owner (the Account Holder) |
| **Cost** | None |
| **Lead time** | Minutes. The first time, the Account Holder must click **Request Access** for the API. |

> ⚠️ **The private key is a secret and downloads exactly once** — "Apple doesn't keep a copy". It goes
> from the download folder into a GitHub secret and is then deleted. Never commit it or paste it into
> an issue, PR, chat or agent session.

## Prerequisites

- An active membership — [`apple-developer-enrollment.md`](apple-developer-enrollment.md).
- Admin access to the GitHub repository's **Settings → Environments** and **Secrets and variables**.

No app record is needed first: a team key applies to the whole team, not to one app.

## Steps — in this order

The click-by-click steps live in the owner checklist in
[`mobile-store-release.md`](mobile-store-release.md) (items 1, 3, 5 and 6), next to the workflow that
consumes them; this runbook does not repeat them. What to know while following them:

1. **GitHub environment first** — checklist item 1: create `testflight` with **required reviewers**
   and the `main`-only branch rule. GitHub silently creates a missing environment **unprotected** the
   first time a workflow names it, so the release workflow reads the environment through the API and
   refuses to release — a warning and no upload — unless it has a required-reviewers rule. An
   environment secret also cannot be stored until its environment exists.
2. **Request access, once.** App Store Connect → **Users and Access → Integrations → App Store Connect
   API**. If prompted, the Account Holder clicks **Request Access** and accepts the terms.
3. **Generate a Team Key with role Developer** — checklist item 5. Before choosing the role:
   - a team key "is applied across all apps, so app access can't be limited", and its name and role
     cannot be edited later. If this Apple team will ever hold another app, the key can touch it too;
   - Developer is the lowest role that can upload builds and manage *internal* TestFlight groups; it
     can only *read* external groups. If CI should ever submit builds to **external** testers, the
     key must be **App Manager** — revoke this one and create a new one then, rather than
     over-granting now;
   - Apple's role table marks "Upload builds" for Developer as needing access to Certificates,
     Identifiers & Profiles. If Apple refuses the first upload, fall back to App Manager.
4. **Store the values last** — checklist item 6, under these exact names:

   | Name | Kind | Where |
   |---|---|---|
   | `ASC_API_KEY_P8` | **Secret** | **Environment secret** on `testflight` |
   | `ASC_KEY_ID` | Variable | Repository variable |
   | `ASC_ISSUER_ID` | Variable | Repository variable |

   The Key ID and Issuer ID are identifiers, not secrets — useless without the private key — and the
   workflow's planning job must read them before the approval gate, which is why they are plain
   variables. Only the `.p8` is a secret, and as an *environment* secret it is released only to a job
   a reviewer has approved. Setting both variables switches the TestFlight half of the release
   workflow on, which is why they come after the gate exists.
5. Delete the downloaded `.p8` file and empty the trash (keep the copy in your password manager).

## Verify

- The key appears under Team Keys as **Active** with role Developer.
- Settings → Environments shows `testflight` with a required reviewer and one secret; Variables shows
  `ASC_KEY_ID` and `ASC_ISSUER_ID`.
- An approved `CD - Mobile Store Release` run uploads a build that appears under **TestFlight → iOS
  builds** (release runbook, checklist item 14).

## Rotation and revocation

- **Rotate** yearly or when anyone with repository-admin access leaves: generate a new key, replace
  `ASC_API_KEY_P8` and `ASC_KEY_ID` (the Issuer ID does not change), confirm one upload, then revoke the old key.
- **Revoke** on any suspected leak: Users and Access → Integrations → select the key → **Revoke**.
  "An API key can't be reinstated once revoked."

## What depends on this

- The TestFlight half of `CD - Mobile Store Release` ([`mobile-store-release.md`](mobile-store-release.md)).

## Sources

Fetched from Apple's official pages on 2026-12-12.

- Where keys live, Request Access, team keys: <https://developer.apple.com/help/app-store-connect/get-started/app-store-connect-api/>
- One-time download, individual-key limits, revocation: <https://developer.apple.com/documentation/appstoreconnectapi/creating-api-keys-for-app-store-connect-api>
- Roles and "Upload builds": <https://developer.apple.com/help/account/access/roles/>

Not confirmed on the fetched pages: the literal `.p8` extension and the "Issuer ID" label (both are
long-standing and are what upload tools ask for), and whether a Developer-role *key* uploads without
further setup — hence the fallback in step 3.
