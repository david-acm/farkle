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

## Steps

1. App Store Connect → **Users and Access → Integrations → App Store Connect API**. If prompted,
   **Request Access** (Account Holder only) and accept the terms.
2. Under **Team Keys**, click **+**. Name it `hotdice-ci-upload`.
3. **Access: Developer.** That is the lowest role that can upload builds and manage *internal*
   TestFlight groups. Two things to know before choosing:
   - A team key "is applied across all apps, so app access can't be limited", and its name and role
     cannot be edited later. If this Apple team will ever hold another app, the key can touch it too.
   - Developer can only *read* external TestFlight groups. If issue #340 decides CI should also submit
     builds to **external** testers, the key must be **App Manager** — revoke this one and create a
     new one then, rather than over-granting now.
   - Apple's role table marks "Upload builds" for Developer as needing **access to Certificates,
     Identifiers & Profiles**. That is a setting on *people*; for a key, confirm the upload works in
     the Verify step and fall back to App Manager only if it does not.
4. Click **Generate**, then **Download** the private key (a `.p8` file). Copy the **Key ID** shown in
   the row and the **Issuer ID** shown above the table.
5. **Create the `testflight` environment.** Repository → Settings → Environments → New environment →
   `testflight`. Add **Required reviewers** (the owner). This is the approval gate in front of every
   TestFlight upload, and it is what keeps the key away from an unapproved run. **Do this before
   step 6, in this order.** GitHub silently creates a missing environment **unprotected** the first time a workflow names it, so the release workflow reads the environment through the API and refuses to release — a warning and no upload — unless it has a required-reviewers rule. An
   environment secret also cannot be stored until its environment exists.
6. **Store the values** under the names issue #340's release workflow reads:

   | Name | Kind | Where | Value |
   |---|---|---|---|
   | `ASC_API_KEY_P8` | **Secret** | **Environment secret** on `testflight` | the full text of the `.p8` file, including the `BEGIN`/`END` lines |
   | `ASC_KEY_ID` | Variable | Repository variable (Settings → Secrets and variables → Actions → Variables) | the Key ID |
   | `ASC_ISSUER_ID` | Variable | Repository variable | the Issuer ID |

   The Key ID and Issuer ID are identifiers, not secrets — useless without the private key — which is
   why they are plain variables. Only the `.p8` is a secret, and as an *environment* secret it can be
   read only by a job that a reviewer has approved.
7. Delete the downloaded `.p8` file and empty the trash.

## Verify

- The key appears under Team Keys as **Active** with role Developer.
- Settings → Environments shows `testflight` with a required reviewer and one secret; Variables shows
  `ASC_KEY_ID` and `ASC_ISSUER_ID`.
- After issue #340 lands: a release run uploads a build that appears under **TestFlight → iOS builds**.
  Before that there is nothing to run.

## Rotation and revocation

- **Rotate** yearly or when anyone with repository-admin access leaves: generate a new key, replace
  `ASC_API_KEY_P8` and `ASC_KEY_ID` (the Issuer ID does not change), confirm one upload, then revoke the old key.
- **Revoke** on any suspected leak: Users and Access → Integrations → select the key → **Revoke**.
  "An API key can't be reinstated once revoked."

## What depends on this

- Issue #340 (CD to TestFlight).

## Sources

Fetched from Apple's official pages on 2026-12-12.

- Where keys live, Request Access, team keys: <https://developer.apple.com/help/app-store-connect/get-started/app-store-connect-api/>
- One-time download, individual-key limits, revocation: <https://developer.apple.com/documentation/appstoreconnectapi/creating-api-keys-for-app-store-connect-api>
- Roles and "Upload builds": <https://developer.apple.com/help/account/access/roles/>

Not confirmed on the fetched pages: the literal `.p8` extension and the "Issuer ID" label (both are
long-standing and are what upload tools ask for), and whether a Developer-role *key* uploads without
further setup — hence the fallback in step 3.
