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
- The app record exists in App Store Connect (create it in
  [`store-testing-tracks.md`](store-testing-tracks.md), step A1) with bundle id `com.davidacm.hotdice`.
- Admin access to the GitHub repository's Actions secrets.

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
5. Store three GitHub secrets (Settings → Secrets and variables → Actions):

   | Secret | Value |
   |---|---|
   | `APP_STORE_CONNECT_KEY_ID` | the Key ID |
   | `APP_STORE_CONNECT_ISSUER_ID` | the Issuer ID |
   | `APP_STORE_CONNECT_PRIVATE_KEY` | the full text of the `.p8` file, including the `BEGIN`/`END` lines |

   If issue #340 gates the store deploy with a GitHub **environment**, store them there as environment
   secrets. (The names are this runbook's proposal; issue #340's workflow is the consumer — keep the
   two in step.) The Key ID and Issuer ID are identifiers rather than secrets, but keeping all three
   together avoids a half-configured state.
6. Delete the downloaded `.p8` file and empty the trash.

## Verify

- The key appears under Team Keys as **Active** with role Developer.
- After issue #340 lands: a release run uploads a build that appears under **TestFlight → iOS builds**.
  Before that there is nothing to run.

## Rotation and revocation

- **Rotate** yearly or when anyone with repository-admin access leaves: generate a new key, replace
  the three secrets, confirm one upload, then revoke the old key.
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
