# Play publisher service account

The credential the release workflow (issue #340) uses to upload bundles to Google Play. It is a Google
Cloud **service account**, invited into the Play Console as a user with the narrowest permission that
can publish to a testing track.

| | |
|---|---|
| **Who** | The repository owner |
| **Cost** | None (no billing account is needed for this API) |
| **Lead time** | Minutes to create; permissions "may take up to 48 hours" to take effect |

> ⚠️ **The JSON key is a secret.** It goes from your browser's download folder straight into a GitHub
> secret and is then deleted. It is never committed, pasted into an issue, a PR, a chat or an agent
> session, and never base64-printed to a terminal that is being recorded.

## Prerequisites

- The app exists in Play Console and has had its first manual upload — [`play-app-signing.md`](play-app-signing.md).
- You are the Play Console account owner (or have **Manage users and permissions**).
- Admin access to the GitHub repository's **Settings → Secrets and variables → Actions**.

## Steps

1. **Google Cloud project.** In <https://console.cloud.google.com>, signed in with the same Google
   account, create a project named `hotdice-play-publishing` (or reuse one you already own).
2. **Enable the API.** APIs & Services → Library → search **Google Play Android Developer API** → Enable.
3. **Create the service account.** IAM & Admin → Service Accounts → **Create service account**. Name it
   `hotdice-play-publisher`. Grant it **no** Google Cloud roles (skip both optional steps) — its rights
   come from Play Console, not from Cloud IAM. Copy its email
   (`hotdice-play-publisher@<project>.iam.gserviceaccount.com`).
4. **Create a key.** Open the service account → Keys → Add key → Create new key → **JSON**. A file
   downloads once; it cannot be downloaded again.
5. **Invite it in Play Console.** Play Console → **Users and permissions → Invite new users**. Paste the
   service-account email. Under **App permissions**, add **HotDice only** and tick **Release apps to
   testing tracks** — nothing else. Do not grant account-level permissions, and do not grant
   **Release to production**: promoting to production stays a human action in the console. Send the
   invite (service accounts accept automatically).
6. **Store the key as a GitHub secret.** Repository → Settings → Secrets and variables → Actions → New
   repository secret:

   | Secret | Value |
   |---|---|
   | `PLAY_SERVICE_ACCOUNT_JSON` | the entire contents of the downloaded JSON file |

   If issue #340 puts the store deploy behind a GitHub **environment** with required reviewers, store
   it as an *environment* secret there instead, so an unapproved run cannot read it. (The secret name
   is this runbook's proposal; issue #340's workflow is the consumer and may settle a different one —
   keep the two in step.)
7. **Delete the downloaded file** and empty the trash.

## Verify

- Play Console → Users and permissions lists the service account with exactly one app and one permission.
- After issue #340 lands: a release-workflow run uploads to the internal track. Before that, there is
  nothing to run — do not "test" the key by pasting it into a third-party tool.

## Rotation and revocation

- **Rotate** (yearly, or whenever someone with access leaves): create a new JSON key (step 4), replace
  the secret (step 6), confirm one release run, then delete the old key in Google Cloud.
- **Revoke** (suspected leak): delete the key in Google Cloud immediately — uploads stop at once — and
  remove the user in Play Console if the account itself is suspect.

## What depends on this

- Issue #340 (CD to the Play internal track) cannot authenticate without this secret.

## Sources

Checked 2026-12-12 from search excerpts of Google's official pages (not full-page reads).

- Setup flow (Cloud project → enable API → service account → invite under Users and permissions):
  <https://developers.google.com/android-publisher/getting_started>
- Permission names: <https://support.google.com/googleplay/android-developer/answer/9844686>
  (API name of "Release apps to testing tracks": `CAN_MANAGE_TRACK_APKS`)
- OAuth scope used by upload tools: `https://www.googleapis.com/auth/androidpublisher`

Not confirmed: older guides describe a Play Console **API access** page for linking a Cloud project.
The current official getting-started guide does not use it; if your console still shows that page,
linking there is harmless but not needed.
