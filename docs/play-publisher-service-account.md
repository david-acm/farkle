# Play publisher identity — keyless, via Workload Identity Federation

How the release workflow (issue #340) proves to Google Play that it may upload a bundle — **without
any stored key**. GitHub Actions presents its own short-lived OIDC token; Google Cloud exchanges it,
through **Workload Identity Federation**, for a one-hour access token for a **service account**; and
that service account has been invited into the Play Console with the narrowest permission that can
publish to a testing track.

There is **no service-account JSON key** in this design — none is created, downloaded or stored.
That is deliberate: Google's own guidance is that service-account keys "can present a security risk
if they are not managed correctly" and that federation "eliminates the maintenance and security
burden" of them. Nothing here is a secret; the five values below are plain repository **variables**.

| | |
|---|---|
| **Who** | The repository owner (Google Cloud, Play Console and GitHub settings) |
| **Cost** | None (no billing account is needed for these APIs) |
| **Lead time** | 30 minutes. IAM changes can take about 5 minutes to apply; Play Console permission changes "may take up to 48 hours" |

> **Agreed with issue #340, not yet proven end to end.** The roles, the attribute condition, the
> Play Console permission and the names below are the ones issue #340's release workflow (branch
> `feature/340-store-release-cd`) is written against. What is established: the role requirement comes
> from the `google-github-actions/auth` README. What is **reasoned, not proven**: that Google Play
> accepts the impersonated service-account token — no upload has been made yet, and Google's Android
> Publisher pages could not be opened while this was written. The owner's first approved run is the
> proof; if it fails at the Google step, use the fallback at the end of this runbook.

## Prerequisites

- The app exists in Play Console and has had its first manual upload — [`play-app-signing.md`](play-app-signing.md).
- You are the Play Console account owner (or have **Manage users and permissions**).
- The `gcloud` CLI signed in as a project owner, or the Google Cloud console.
- Admin access to the GitHub repository's **Settings → Environments** and **Secrets and variables**.

## Steps

**Order matters: create the GitHub environment first.** Do step 6.1 (the `google-play-internal`
environment **with required reviewers**) before anything else, and set the variables last. GitHub silently creates a missing environment **unprotected** the first time a workflow names it, so the release workflow reads the environment through the API and refuses to release — a warning and no upload — unless it has a required-reviewers rule.
The provider condition in step 2 also names that environment, so it should exist, protected, before
Google is told to trust it.

Set these once in your shell; nothing below is sensitive.

```bash
PROJECT_ID=hotdice-play-publishing        # your Google Cloud project id
GITHUB_REPO=david-acm/farkle              # owner/name of this repository
SA_NAME=hotdice-play-publisher
```

### 1. Google Cloud project and APIs

1. Create the project (or reuse one you own) in <https://console.cloud.google.com>.
2. Enable two APIs (APIs & Services → Library): **Google Play Android Developer API** and **IAM
   Service Account Credentials API**. (If creating the pool in step 2 reports that the Security Token
   Service or IAM API is not enabled, enable that one too — some projects have them on by default.)
3. Note the **project number** (Cloud console → project dashboard). The provider's resource name uses
   the number, not the id.

### 2. Workload identity pool and GitHub provider — restricted to this repository

Take the complete command lines from the *Setup* section of the `google-github-actions/auth` README
(linked under Sources) rather than from memory; the essentials are:

```bash
gcloud iam workload-identity-pools create "github" \
  --project="${PROJECT_ID}" --location="global" --display-name="GitHub Actions"

gcloud iam workload-identity-pools providers create-oidc "farkle" \
  --project="${PROJECT_ID}" --location="global" --workload-identity-pool="github" \
  --issuer-uri="https://token.actions.githubusercontent.com" \
  --attribute-mapping="google.subject=assertion.sub,attribute.repository=assertion.repository,attribute.repository_owner=assertion.repository_owner" \
  --attribute-condition="assertion.repository=='${GITHUB_REPO}' && assertion.environment=='google-play-internal'"
```

- **The attribute condition is the security boundary.** GitHub uses one token issuer for every
  repository on github.com, so a provider with no condition would accept a token from *anyone's*
  workflow. "Always add an Attribute Condition to restrict entry into the Workload Identity Pool."
- The condition has two halves on purpose: the token must come from **this repository** *and* from a
  job running in the **`google-play-internal` environment** — the one with required reviewers
  (step 6). A workflow elsewhere in the repository, or one nobody approved, cannot mint a token.
- A claim must be mapped before a *binding* can use it — hence `attribute.repository` in the mapping,
  which step 4's member refers to.
- Google's guidance prefers the immutable numeric claims (`repository_id`, `repository_owner_id`)
  over names, because a deleted-and-recreated name could be claimed by someone else. If you want
  that extra hardening, condition on `assertion.repository_id == '<numeric id>'` — ⚠️ the exact
  syntax was not confirmed here; check Google's guide.

### 3. Service account, with no Cloud roles

```bash
gcloud iam service-accounts create "${SA_NAME}" --project="${PROJECT_ID}" \
  --display-name="HotDice Play publisher (CI, keyless)"
```

Grant it **no Google Cloud project roles**: its right to publish comes from the Play Console
invitation in step 5, not from Cloud IAM. **Do not create a key for it.**

### 4. Allow this repository's workflows to impersonate it

```bash
POOL_NAME=$(gcloud iam workload-identity-pools describe "github" \
  --project="${PROJECT_ID}" --location="global" --format="value(name)")

gcloud iam service-accounts add-iam-policy-binding \
  "${SA_NAME}@${PROJECT_ID}.iam.gserviceaccount.com" --project="${PROJECT_ID}" \
  --role="roles/iam.workloadIdentityUser" \
  --member="principalSet://iam.googleapis.com/${POOL_NAME}/attribute.repository/${GITHUB_REPO}"
```

This is the **only Google Cloud grant** in the whole setup: no project role, and no
`roles/iam.serviceAccountTokenCreator`. Allow up to five minutes for IAM changes to take effect
before the first run.

### 5. Invite the service account in Play Console

Play Console → **Users and permissions → Invite new users**. Paste
`hotdice-play-publisher@<project id>.iam.gserviceaccount.com`. Under **App permissions** add
**HotDice only** and tick **Release apps to testing tracks** — nothing else. Do not grant
account-level permissions, and do not grant **Release to production**: promotion to production stays
a human action in the console.

### 6. GitHub: environment and variables

1. **(Do this first.)** Repository → Settings → Environments → New environment →
   **`google-play-internal`**. Add **Required reviewers** (the owner). This is the approval gate in
   front of every Play upload.
2. **(Do this last.)** Settings → Secrets and variables → Actions → **Variables** → add three
   repository variables:

   | Variable | Value |
   |---|---|
   | `PLAY_WORKLOAD_IDENTITY_PROVIDER` | `projects/<project number>/locations/global/workloadIdentityPools/github/providers/farkle` — the provider's full resource name, with the project **number** |
   | `PLAY_SERVICE_ACCOUNT_EMAIL` | `hotdice-play-publisher@<project id>.iam.gserviceaccount.com` |
   | `PLAY_PACKAGE_NAME` | `com.davidacm.hotdice` — `<ApplicationId>` in `src/HotDice.Shell/HotDice.Shell.csproj`. The workflow defaults to this value, so the variable is needed only if the id ever differs |

There is nothing to delete afterwards, because nothing was downloaded.

**The first upload is still manual.** The Play Developer API cannot create an app's first release;
that is done by hand in [`play-app-signing.md`](play-app-signing.md) step 4. Until it has been, the
release workflow stops with a message saying so.

## Fallback — only if the first approved run fails at the Google step

If Google Play rejects the federated token, the documented fallback is a conventional key, scoped as
tightly as a key can be:

1. Google Cloud → the service account → Keys → Add key → **JSON**. The file downloads once.
2. Store its full contents as an **environment secret on `google-play-internal`** (not a repository
   secret), under the name issue #340's workflow passes to the auth action as `credentials_json` —
   take the exact name from that workflow's release runbook.
3. Delete the downloaded file. Record in `store-readiness.md` that the fallback is in use, and rotate
   the key yearly (create a new key, replace the secret, confirm one run, delete the old key).

> ⚠️ A JSON key is a long-lived secret: never commit it or paste it into an issue, PR, chat or agent
> session. Prefer fixing the federation setup over living on the fallback.

## Verify

- `gcloud iam service-accounts keys list --iam-account="${SA_NAME}@${PROJECT_ID}.iam.gserviceaccount.com"`
  shows **no user-managed keys**.
- `gcloud iam workload-identity-pools providers describe farkle --project="${PROJECT_ID}" --location=global --workload-identity-pool=github`
  shows the attribute condition naming this repository.
- Settings → Environments shows `google-play-internal` with a required reviewer.
- Play Console → Users and permissions lists the service account with exactly one app and one permission.
- After issue #340 lands: an **approved** release run authenticates (the workflow needs
  `permissions: id-token: write`) and uploads to the internal track — this is the first real proof
  that Google Play accepts the federated identity. A job outside the `google-play-internal`
  environment, or from another repository, must fail at the authentication step.

## Rotation and revocation

There is no key to rotate. To **revoke** access immediately, do any one of: remove the user in Play
Console; delete the IAM binding from step 4; or disable the provider. To move the app to another
repository, change the attribute condition and the binding to the new `owner/name`.

## What depends on this

- Issue #340 (CD to the Play internal track) cannot authenticate without the three variables, the
  `google-play-internal` environment and the Play Console invitation.

## Sources

Checked 2026-12-12.

- `google-github-actions/auth` README — **read directly**: attribute mapping and condition, the
  `principalSet://…/attribute.repository/…` member, `roles/iam.workloadIdentityUser`, the
  `workload_identity_provider` format, `id-token: write`, propagation time:
  <https://github.com/google-github-actions/auth/blob/main/README.md>
- Google Cloud, Workload Identity Federation with deployment pipelines — from search excerpts only
  (the page could not be opened from the authoring environment):
  <https://cloud.google.com/iam/docs/workload-identity-federation-with-deployment-pipelines>
- Google Cloud, best practices for service-account keys — excerpts: <https://cloud.google.com/iam/docs/best-practices-for-managing-service-account-keys>
- Google Play Developer API getting started (create project → enable API → service account → invite
  under Users and permissions) — excerpts: <https://developers.google.com/android-publisher/getting_started>
- Play Console permission names — excerpts: <https://support.google.com/googleplay/android-developer/answer/9844686>

**Not confirmed:** the `gcloud` flag spellings beyond those quoted in the README (copy the full lines
from it); that Google rejects a GitHub provider created without a condition (it is at minimum
strongly required by guidance); the numeric-id condition syntax; and — the one that matters — **that
Google Play accepts the impersonated token**, which stays unproven until the first approved upload.
