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

> **Pending confirmation from issue #340.** The release workflow is being written on branch
> `feature/340-store-release-cd`. The variable names, environment names and overall design below are
> the agreed ones. The **exact Google Cloud roles** and the **exact Play Console permission** the
> workflow needs are still being confirmed by that work — where a step says *pending*, use the value
> shown as the starting point and correct this runbook when issue #340's release runbook lands.

## Prerequisites

- The app exists in Play Console and has had its first manual upload — [`play-app-signing.md`](play-app-signing.md).
- You are the Play Console account owner (or have **Manage users and permissions**).
- The `gcloud` CLI signed in as a project owner, or the Google Cloud console.
- Admin access to the GitHub repository's **Settings → Environments** and **Secrets and variables**.

## Steps

Set these once in your shell; nothing below is sensitive.

```bash
PROJECT_ID=hotdice-play-publishing        # your Google Cloud project id
GITHUB_REPO=david-acm/farkle              # owner/name of this repository
SA_NAME=hotdice-play-publisher
```

### 1. Google Cloud project and APIs

1. Create the project (or reuse one you own) in <https://console.cloud.google.com>.
2. Enable four APIs (APIs & Services → Library): **Google Play Android Developer API**, **IAM
   Service Account Credentials API**, **Security Token Service API**, and **Identity and Access
   Management (IAM) API**.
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
  --attribute-condition="assertion.repository == '${GITHUB_REPO}'"
```

- **The attribute condition is the security boundary.** GitHub uses one token issuer for every
  repository on github.com, so a provider with no condition would accept a token from *anyone's*
  workflow. "Always add an Attribute Condition to restrict entry into the Workload Identity Pool."
- A claim must be mapped before a condition or a binding can use it — hence `attribute.repository`
  in the mapping.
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
invitation in step 5, not from Cloud IAM. (*Pending issue #340:* no Cloud role is expected to be
needed; an explicit Google statement to that effect was not found.) **Do not create a key for it.**

### 4. Allow this repository's workflows to impersonate it

```bash
POOL_NAME=$(gcloud iam workload-identity-pools describe "github" \
  --project="${PROJECT_ID}" --location="global" --format="value(name)")

gcloud iam service-accounts add-iam-policy-binding \
  "${SA_NAME}@${PROJECT_ID}.iam.gserviceaccount.com" --project="${PROJECT_ID}" \
  --role="roles/iam.workloadIdentityUser" \
  --member="principalSet://iam.googleapis.com/${POOL_NAME}/attribute.repository/${GITHUB_REPO}"
```

`roles/iam.workloadIdentityUser` is the only role the auth action's documentation lists for this
path. (*Pending issue #340:* if the workflow reports a permission error when minting the access
token, the missing role is most likely `roles/iam.serviceAccountTokenCreator` on the same member —
add it only if needed.)

### 5. Invite the service account in Play Console

Play Console → **Users and permissions → Invite new users**. Paste
`hotdice-play-publisher@<project id>.iam.gserviceaccount.com`. Under **App permissions** add
**HotDice only** and tick **Release apps to testing tracks** — nothing else. Do not grant
account-level permissions, and do not grant **Release to production**: promotion to production stays
a human action in the console. (*Pending issue #340:* this is the narrowest permission that covers
an internal-track upload according to Google's permission list; confirm against the first real run.)

### 6. GitHub: environment and variables

1. Repository → Settings → Environments → New environment → **`google-play-internal`**. Add
   **Required reviewers** (the owner). This is the approval gate in front of every Play upload.
2. Settings → Secrets and variables → Actions → **Variables** → add three repository variables:

   | Variable | Value |
   |---|---|
   | `PLAY_WORKLOAD_IDENTITY_PROVIDER` | `projects/<project number>/locations/global/workloadIdentityPools/github/providers/farkle` — the provider's full resource name, with the project **number** |
   | `PLAY_SERVICE_ACCOUNT_EMAIL` | `hotdice-play-publisher@<project id>.iam.gserviceaccount.com` |
   | `PLAY_PACKAGE_NAME` | `com.davidacm.hotdice` — `<ApplicationId>` in `src/HotDice.Shell/HotDice.Shell.csproj` (*pending issue #340's confirmation that the workflow reads it from this variable*) |

There is nothing to delete afterwards, because nothing was downloaded.

**Optional hardening.** The binding in step 4 lets any workflow in this repository impersonate the
publisher; the GitHub environment's reviewers are what stop an unapproved run. To make Google enforce
the environment too, map `attribute.environment=assertion.environment` in step 2 and bind on
`attribute.environment/google-play-internal` instead — ⚠️ not confirmed as a Google-documented
mapping; and note GitHub has announced a new immutable form for the token's `sub` claim on newer
repositories, so do not pin on `sub` without looking at a real token.

## Verify

- `gcloud iam service-accounts keys list --iam-account="${SA_NAME}@${PROJECT_ID}.iam.gserviceaccount.com"`
  shows **no user-managed keys**.
- `gcloud iam workload-identity-pools providers describe farkle --project="${PROJECT_ID}" --location=global --workload-identity-pool=github`
  shows the attribute condition naming this repository.
- Play Console → Users and permissions lists the service account with exactly one app and one permission.
- After issue #340 lands: an approved release run authenticates (the workflow needs
  `permissions: id-token: write`) and uploads to the internal track. A run from a fork or another
  repository must fail at the authentication step.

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
strongly required by guidance); the numeric-id condition syntax; whether the Play Developer API
accepts federated identities directly (this runbook uses service-account impersonation, which the
auth action requires for OAuth access tokens); and the items marked *pending issue #340* above.
