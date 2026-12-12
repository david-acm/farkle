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

> **The setup steps live in one place:** the owner checklist in
> [`mobile-store-release.md`](mobile-store-release.md) (items 1–2 and 8–11), next to the workflow that
> consumes them. This runbook does not repeat them. It covers what comes before and around them:
> prerequisites, the order, why each piece is there, how to check the result, and how to revoke.
>
> **Not yet proven end to end.** That Google Play accepts the impersonated service-account token is
> reasoned, not demonstrated — no upload has been made, and Google's Android Publisher pages could not
> be opened while this was written. The owner's first approved release run is the proof; the release
> runbook documents the fallback if it fails at the Google step.

## Prerequisites

- The app exists in Play Console and has had its first manual upload — [`play-app-signing.md`](play-app-signing.md).
  (The release runbook lists that upload as its item 11; do it first, it is the same upload.)
- You are the Play Console account owner (or have **Manage users and permissions**).
- The `gcloud` CLI signed in as owner of a Google Cloud project, or the Google Cloud console.
- Admin access to the GitHub repository's **Settings → Environments** and **Secrets and variables**.

## Steps — in this order

1. **GitHub environment first.** Create `google-play-internal` with **required reviewers** and the
   `main`-only branch rule — release runbook, checklist item 2. GitHub silently creates a missing
   environment **unprotected** the first time a workflow names it, so the release workflow reads the
   environment through the API and refuses to release — a warning and no upload — unless it has a
   required-reviewers rule. The Google provider condition also names this environment, so it should
   exist, protected, before Google is told to trust it.
2. **Google Cloud: APIs, service account, pool, provider, binding** — checklist items 8 and 9, which
   give the exact `gcloud` commands. What each piece is for:
   - the **attribute condition** is the security boundary. GitHub uses one token issuer for every
     repository, so the provider must name **this repository** *and* the **gated environment**; a
     workflow elsewhere, or one nobody approved, then cannot mint a token;
   - the service account gets **no Google Cloud project role** and **no key**. Its only Cloud grant
     is `roles/iam.workloadIdentityUser` on itself, to this repository's principal set;
   - IAM changes take up to five minutes to apply.
3. **Play Console invitation** — checklist item 10: the service-account email, **HotDice only**,
   **Release to testing tracks** only. Do not grant account-level permissions or **Release to
   production**: promotion to production stays a human action in the console. Play Console
   permission changes "may take up to 48 hours".
4. **Repository variables last** — `PLAY_WORKLOAD_IDENTITY_PROVIDER` and `PLAY_SERVICE_ACCOUNT_EMAIL`
   (the table under "Configuration the workflows expect" in the release runbook gives their formats;
   the provider path uses the project **number**, not its id). Setting both switches the Play half
   of the release workflow on, which is why they come after the gate exists. `PLAY_PACKAGE_NAME`
   (defaults to `com.davidacm.hotdice`) and `PLAY_RELEASE_STATUS` are optional.

There is nothing to delete afterwards, because nothing was downloaded.

## Verify

- Settings → Environments shows `google-play-internal` with a required reviewer.
- `gcloud iam service-accounts keys list --iam-account=<service account email>` shows **no
  user-managed keys**.
- `gcloud iam workload-identity-pools providers describe <provider> --location=global --workload-identity-pool=<pool>`
  shows the attribute condition naming this repository and the `google-play-internal` environment.
- Play Console → Users and permissions lists the service account with exactly one app and one permission.
- An **approved** release run authenticates and uploads to the internal track — the first real proof
  that Google Play accepts the federated identity (release runbook, checklist item 14). A job outside
  the environment, or from another repository, must fail at the authentication step.

## If the first approved run fails at the Google step

The release runbook (end of checklist item 9) documents the fallback: a service-account JSON key
stored as a secret in the `google-play-internal` environment and passed to the auth step as
`credentials_json`, which also needs a one-line workflow change. A JSON key is a long-lived secret —
never commit it or paste it into an issue, PR, chat or agent session — so prefer fixing the
federation setup, and record in [`store-readiness.md`](store-readiness.md) if the fallback is in use.

## Rotation and revocation

There is no key to rotate. To **revoke** access immediately, do any one of: remove the user in Play
Console; delete the `roles/iam.workloadIdentityUser` binding on the service account; or disable the provider. To move the app to another
repository, change the attribute condition and the binding to the new `owner/name`.

## What depends on this

- The Play half of `CD - Mobile Store Release` ([`mobile-store-release.md`](mobile-store-release.md))
  cannot authenticate without the two variables, the `google-play-internal` environment and the Play
  Console invitation.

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

**Not confirmed:** that Google rejects a GitHub provider created without a condition (it is at
minimum strongly required by guidance); and — the one that matters — **that Google Play accepts the
impersonated token**, which stays unproven until the first approved upload.
