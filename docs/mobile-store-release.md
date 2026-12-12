# Mobile store release — TestFlight + Google Play internal track (#340)

How a signed HotDice build gets from `main` to testers' phones, how the approval gates work, how
to re-run, roll back, and rotate credentials. Companion runbooks:
[`mobile-signing-secrets.md`](mobile-signing-secrets.md) (the build-signing material) and the store
enrollment / publisher-credential runbooks from #341.

## The pipeline

```
merge to main
  └─ CD - Mobile Device Builds (mobile-build.yml, #338)     signed .aab + .ipa as workflow artifacts
       └─ workflow_run ─▶ CD - Mobile Store Release (mobile-release.yml)
            plan            ungated · resolve the build run · check the .aab signature · release/skip per store
            ├─ testflight   environment `testflight`            ⏸ required reviewer ▶ altool → App Store Connect → TestFlight
            │                 └─ then: wait until App Store Connect has processed it for testers   (#345)
            ├─ google-play  environment `google-play-internal`  ⏸ required reviewer ▶ Android Publisher API → internal track
            │                 └─ then: read the track back — this versionCode is on it            (#345)
            │    └─ released-android-smoke   emulator happy path on the released .aab, vs production (#345)
            └─ released-report               one summary table of the checks above (report-only)
```

Release-channel checks (#345) are described in [their own section](#release-channel-checks-345).

- **Additive to web CD.** `app-release.yml` / `infra-deploy.yml` deploy the web app to Azure; this
  workflow only talks to the stores. Different trigger, different environments, its own
  `mobile-store-release` concurrency group (never the web `workload-deploy` lock).
- **Nothing configured → nothing happens.** With no store variables set, `plan` succeeds and writes
  a notice per store naming what to set. The gated jobs are *skipped*, so no approval request is
  raised either. That is the state of the repo until the owner finishes the checklist below.
- **Only `main` ships.** The build workflow can be dispatched on any branch, so the release checks
  the run itself: it must be `mobile-build.yml`, `success`, branch `main`, event `push`/`workflow_dispatch`
  (`.github/scripts/mobile-release-resolve.sh`).
- **Never ungated.** GitHub silently creates a missing environment on first use *without*
  protection, so `plan` reads each store's environment and refuses to release (warning, no upload)
  unless it exists with a **required reviewers** rule. Create the environments before setting the variables.
- **Only store-ready artifacts ship.** An unsigned or **debug-signed** `.aab` (what the build makes
  without the upload keystore) and a missing `.ipa` (the iOS build makes none without signing) are
  skipped with a notice, not uploaded (`.github/scripts/mobile-release-plan.sh`).

The scripts are tested store-free in `tests/scripts/mobile-release.test.sh` (CI: `CI - Mobile Scripts`):

```bash
bash tests/scripts/mobile-release.test.sh
```

## Configuration the workflows expect

| Name | Kind | Where | Value |
|---|---|---|---|
| `ASC_KEY_ID` | variable | repository | App Store Connect API key id (10 characters) |
| `ASC_ISSUER_ID` | variable | repository | App Store Connect issuer id (UUID, top of the API keys page) |
| `ASC_API_KEY_P8` | **secret** | **environment `testflight`** | the full text of `AuthKey_<id>.p8`, including the `BEGIN`/`END` lines |
| `PLAY_WORKLOAD_IDENTITY_PROVIDER` | variable | repository | `projects/<number>/locations/global/workloadIdentityPools/<pool>/providers/<provider>` |
| `PLAY_SERVICE_ACCOUNT_EMAIL` | variable | repository | the publisher service account, e.g. `play-publisher@<project>.iam.gserviceaccount.com` |
| `PLAY_PACKAGE_NAME` | variable (optional) | repository | defaults to `com.davidacm.hotdice` |
| `PLAY_RELEASE_STATUS` | variable (optional) | repository | `completed` (default) or `draft` — see *Version & track model* |
| `ASC_PROCESSING_TIMEOUT_SECONDS` | variable (optional) | repository | how long the TestFlight check waits for Apple's processing; default `1800` |
| `IOS_BUNDLE_ID` | variable (optional) | repository | defaults to `com.davidacm.hotdice` |
| `HOTDICE_PUBLIC_URL` | variable (optional) | repository | the backend the store build talks to (`MauiProgram.DefaultBackendUrl`); defaults to `https://hotdice.davidacm.dev`. The released-app smoke waits on its `/health/ready` and drives it. |

Why the ids are **variables**, not secrets: the `plan` job runs *before* the approval gate and has
to see whether a store is configured; key ids and the WIF provider path are identifiers, not
credentials. The one real store credential — the `.p8` — lives in the `testflight` **environment**,
so GitHub releases it to a job only after a reviewer approves. Setting the two variables of a pair
switches that store on; setting only one fails `plan` loudly (a typo, not an absent account).

Google Play needs **no secret at all**: the job exchanges its GitHub OIDC token for a one-hour
Google access token by impersonating the publisher service account (Workload Identity Federation).
No service-account JSON key is created, stored or rotated. This replaces the "service-account JSON
as a secret" wording of #340; Google recommends federation over keys, and new Google Cloud
organisations block key creation by default (`iam.disableServiceAccountKeyCreation`).

### Tooling choices

| Store | Tool | Why |
|---|---|---|
| App Store Connect | `xcrun altool --upload-app` with `--apiKey`/`--apiIssuer` (`.github/scripts/testflight-upload.sh`) | Ships with Xcode on the macOS runner: no third-party action ever sees the key. `altool` reads the key from `~/.appstoreconnect/private_keys/AuthKey_<id>.p8`; the script writes it owner-only and deletes it on exit. Apple's own man page marks `--upload-app` as deprecated in favour of `--upload-package`. It is still the command Apple's *Upload builds* help page documents, so it is used here; switch if Apple removes it (see Troubleshooting). |
| Google Play | `google-github-actions/auth@v3` (OIDC → access token) + the Android Publisher v3 *edits* API over `curl` (`.github/scripts/play-upload.sh`) | Google's own maintained auth action; the upload is four documented REST calls (insert edit → upload bundle → set track → commit), small enough to own and test, so no community upload action is handed the token. |

## Owner checklist — what is left to turn this on

Only the repository owner can do these. They need the store accounts from #341.

**GitHub (Settings → Environments):**
1. Create environment **`testflight`**. Under *Deployment protection rules* tick **Required reviewers**
   and add yourself. Under *Deployment branches and tags* choose *Selected branches* → `main`.
2. Create environment **`google-play-internal`** with the same reviewer + `main`-only rule.
3. In `testflight` add the environment secret **`ASC_API_KEY_P8`** (see the iOS steps below).

**Apple (App Store Connect):**
4. Create the app record for bundle id `com.davidacm.hotdice` (Apps → +), if #341 has not.
5. Users and Access → Integrations → **App Store Connect API** → *Team Keys* → generate a key with
   the least role that can upload builds (**Developer**; use App Manager if Apple refuses the upload).
   Download the `.p8` (only possible once). Store a copy in your password manager.
6. Set repository variables `ASC_KEY_ID` + `ASC_ISSUER_ID`, and the `testflight` secret
   `ASC_API_KEY_P8` = the `.p8` file's text. Delete the local download.
   *Export compliance* is answered in the app itself: `Platforms/iOS/Info.plist` sets
   `ITSAppUsesNonExemptEncryption = false`, because HotDice only uses the OS's own HTTPS/TLS (exempt,
   per Apple's *Complying with encryption export regulations*). Without it, App Store Connect holds
   every upload until someone answers the question by hand. If the app ever ships its own
   cryptography, change the key and answer truthfully. A guard test fails if the key goes missing.
7. Make sure the iOS signing secrets exist (`mobile-signing-secrets.md`). Without them there is no
   `.ipa` and TestFlight stays skipped.

**Google (Cloud + Play Console):**
8. In a Google Cloud project, enable the **Google Play Android Developer API** and the **IAM Service
   Account Credentials API**. Create a service account (e.g. `play-publisher`). Do **not** create a key.
9. Create a Workload Identity pool + GitHub OIDC provider, restricted to this repo *and* the gated
   environment, then let it impersonate the service account:
   ```bash
   gcloud iam workload-identity-pools create github --location=global
   gcloud iam workload-identity-pools providers create-oidc github --location=global \
     --workload-identity-pool=github --issuer-uri=https://token.actions.githubusercontent.com \
     --attribute-mapping='google.subject=assertion.sub,attribute.repository=assertion.repository,attribute.environment=assertion.environment' \
     --attribute-condition="assertion.repository=='david-acm/farkle' && assertion.environment=='google-play-internal'"
   gcloud iam service-accounts add-iam-policy-binding play-publisher@<project>.iam.gserviceaccount.com \
     --role=roles/iam.workloadIdentityUser \
     --member='principalSet://iam.googleapis.com/projects/<number>/locations/global/workloadIdentityPools/github/attribute.repository/david-acm/farkle'
   ```
   The `environment` condition means a token can only be minted from the **approved** gated job,
   not from any other workflow in the repository. Pool, provider and IAM changes take up to
   **5 minutes** to propagate. The service account needs **no Google Cloud project role**: its only
   Cloud grant is the `roles/iam.workloadIdentityUser` binding above (on the service account itself),
   and its Play rights come from the Play Console invite in the next step.

   *Why this works, and what is still unproven:* `google-github-actions/auth` with `service_account`
   + `token_format: access_token` calls the IAM Credentials API's `generateAccessToken`, which returns
   an ordinary OAuth token **for the service account** (its README: access tokens require the
   service-account path, not direct federation). The Android Publisher API authorises by the service
   account's email, exactly as it would a key-based token. No upload has been made with it yet. If
   checklist item 14 fails at the Google step with a 401/403 you cannot clear, the fallback is a
   service-account JSON key in the `google-play-internal` environment, passed as `credentials_json`
   to the same auth step (a one-line workflow change).
10. Play Console → **Users and permissions** → invite the service-account email, with app access to
    HotDice and the **Release to testing tracks** permission (nothing more).
11. **Upload the first `.aab` by hand** (Play Console → Testing → Internal testing → Create release),
    using a signed artifact from a `CD - Mobile Device Builds` run. The Publisher API cannot create
    an app's first bundle. Until that first internal release is rolled out the app is a *draft* app,
    and the API only accepts `draft` releases. Set `PLAY_RELEASE_STATUS=draft` meanwhile, or simply
    upload the first one by hand.
12. Set repository variables `PLAY_WORKLOAD_IDENTITY_PROVIDER` (the provider's full resource name,
    `gcloud iam workload-identity-pools providers describe github --location=global --workload-identity-pool=github --format='value(name)'`)
    and `PLAY_SERVICE_ACCOUNT_EMAIL`.
13. Make sure the Android upload-keystore secrets exist (`mobile-signing-secrets.md`). Without them
    the `.aab` is debug-signed and Google Play stays skipped.

**Prove it (the #340 acceptance criteria):**
14. Actions → *CD - Mobile Store Release* → *Run workflow* (leave the run id empty = latest green
    `main` build). `plan` should show both stores `true`, and both upload jobs should sit in
    **Waiting**, which shows the gate blocks an unapproved deploy. **Reject** one of them: its job
    ends without running a step and nothing reaches the store. Approve the other and watch it upload.
15. Re-run and approve both. The build appears under TestFlight (after Apple's processing, typically
    minutes) and under Play Console → Internal testing.

## Day-to-day: how a release goes out

1. Merge to `main`. If the change touches the shell or the shared UI, `CD - Mobile Device Builds` runs.
2. When it succeeds, `CD - Mobile Store Release` starts on its own. Each configured store requests approval.
3. Approve in the run page (*Review deployments*), or from a terminal, which is useful when the
   GitHub mobile app does not show the prompt (`docs/lessons-learned.md`, same as `production`):
   ```bash
   RUN=<release run id>
   gh api repos/david-acm/farkle/actions/runs/$RUN/pending_deployments \
     --jq '.[] | "\(.environment.id) \(.environment.name)"'
   gh api repos/david-acm/farkle/actions/runs/$RUN/pending_deployments \
     -X POST -F "environment_ids[]=<id>" -f state=approved -f comment="ship to testers"
   ```
   Use `state=rejected` to decline. Unreviewed requests expire after 30 days, harmlessly.
4. Testers get it from TestFlight / the Play internal-testing opt-in link.

**Re-run / release an older build:** *Run workflow* with `build_run_id` = the id of a successful
`CD - Mobile Device Builds` run on `main` (from its URL), and `stores` = `both`/`ios`/`android`.
Artifacts are kept **14 days**; older builds are skipped with a notice, so cut a new build instead
(re-run *CD - Mobile Device Builds*; it gets a new, higher version code).

## Release-channel checks (#345)

An upload that `altool` or the Publisher API accepted is not yet a build testers can install. After
each upload, the release run checks the channel itself:

| Check | Where | Proves |
|---|---|---|
| **App Store Connect processing** (`.github/scripts/asc-build-check.sh`) | `testflight` job, after the upload | The build (`CFBundleVersion` = version code) reached `processingState=VALID` and TestFlight reports it `READY_FOR_BETA_TESTING`/`IN_BETA_TESTING`. Polls up to `ASC_PROCESSING_TIMEOUT_SECONDS` with a 20-minute ES256 token minted from the same API key. |
| **Play track** (`.github/scripts/play-track-check.sh`) | `google-play` job, after the commit | The uploaded versionCode is on the `internal` track with the expected status (`completed`, or `draft` when `PLAY_RELEASE_STATUS=draft`). It reads inside a throwaway edit and never commits. |
| **Happy path on the released artifact** | `released-android-smoke` (reusable `mobile-device-android.yml`) | The *same* `.aab` that went to Play is converted to a universal APK with Google's `bundletool` (pinned, checksum-verified), which is what Play serves testers. The job installs it on an emulator, waits on the production backend's `/health/ready`, and drives the device happy path against it (launch → game → SignalR join → roll → keep). Evidence: artifact `released-device-android-<run id>`. |

Everything is **report-only**: a failed check turns the run red and lists it in the
*Release-channel checks* summary, but nothing is rolled back. A store build cannot be unshipped (see
*Rollback posture*), so stopping it is a human decision.

**Store-free until configured.** With no store variables the upload jobs are skipped, and so is
every check: there is nothing to check. The scripts are tested store-free in
`tests/scripts/mobile-release-check.test.sh`, and the job wiring in
`tests/scripts/mobile-workflow-wiring.test.sh`. Both run in `CI - Mobile Scripts`. They first run
for real on the first approved release after the owner finishes the checklist above.

**Not covered: the happy path on the released iOS build.** A store `.ipa` is built for physical
devices (`iphoneos`) and cannot run on a simulator. GitHub runners have no physical iPhone, so iOS
gets the processing check only. The iOS happy path itself is proven per PR on a simulator build
(the iOS job of `CI - Mobile Device UI`, #339). Closing this gap needs a device farm, and that is tracked on #345.

### Release-channel check failed — what a human does

1. **Open the run's *Release-channel checks* summary** to see which row is ❌, then the failing job's log.
2. **TestFlight processing failed / timed out:**
   - `INVALID`/`FAILED`: Apple emails the reason to the account holder. Fix it, merge, and ship a new build.
   - *"still PROCESSING after …"*: Apple is slow, not necessarily broken. Check TestFlight in App
     Store Connect. If the build shows up later, there is nothing to do. Don't re-run the release:
     the build number is already used.
   - `MISSING_EXPORT_COMPLIANCE`: answer the question in App Store Connect for this build, then fix
     `ITSAppUsesNonExemptEncryption` in the shell's `Info.plist` for the next one.
3. **Play track check failed** (*"not on the 'internal' track"*, or an unexpected `draft`/`halted`):
   look at Play Console → Internal testing. A draft needs **Review release → Start rollout**. A
   versionCode that is missing means the commit did not land, so re-run *CD - Mobile Store Release*
   for that build. The version code is unused if the commit failed; if Play says it is used, cut a
   new build.
4. **Released-app happy path failed:** download `released-device-android-<run id>`. Watch the video
   and read `dotnet-test.log`, `failure-page-source` and the backend's `/health/ready` result in the
   log. The device runbook's symptom table applies ([`mobile-device-testing.md`](mobile-device-testing.md)).
   - **Production was not ready** (*"Deployment not ready … after 240s"*): this is a backend problem,
     not the build. See `infra/OPERATIONS.md`, then re-run just this job.
   - **The app itself is broken for testers:** stop it reaching more people. On Play, open Internal
     testing → **Create release** with the previous bundle (*Add from library*). In TestFlight,
     **Expire Build**. Then ship the fix the normal way. Post the run link on the PR that introduced it.
   - **The check flaked** (e.g. the emulator never booted): re-run the failed job. Don't touch the stores.

## Version & track model

- `version_code = github.run_number` of the build workflow (`mobile-version.sh`). It is strictly
  increasing, so each build can be uploaded **once** per store: both stores reject a version they
  have already seen. Re-releasing the *same* build therefore fails at the store (that is expected and
  harmless); ship a fresh build instead.
- The Play release is named by the build version (`marketing.yyyyMMdd.run`); `CFBundleVersion`
  carries the same number for iOS.
- Track: **internal** only (≤ 100 testers, no review). Promoting to closed/open/production stays a
  manual Play Console action for now. On iOS, an upload lands in TestFlight for internal testers.
  External testing (Beta App Review) and App Store submission stay manual too.
- `PLAY_RELEASE_STATUS=completed` rolls the internal release out immediately; `draft` leaves it for
  you to roll out in the Console (required while the Play app itself is still a draft).

## Rollback posture

A store build cannot be "unshipped": a version code, once uploaded, is burned forever.
- **Google Play:** create a new internal release containing an *earlier* bundle (Play Console →
  Internal testing → Create release → *Add from library*), or ship a fixed build. For staged
  production rollouts (later), *Halt rollout*.
- **TestFlight:** open the build in App Store Connect → TestFlight → **Expire Build**. Testers fall
  back to the previous build still available. Then ship a fixed build.
- The fix path is the normal one: merge the fix → new build → approve the release.

## Rotating credentials

- **App Store Connect key:** generate a new Team key → update `ASC_KEY_ID` (variable) and
  `ASC_API_KEY_P8` (the `testflight` secret) together → re-run a release to prove it → **revoke** the
  old key in App Store Connect. Do the same immediately if the `.p8` may have leaked.
- **Google Play:** there is no key to rotate. To cut access, remove the service account in Play
  Console → Users and permissions, or remove its `workloadIdentityUser` binding. To move projects,
  update the two `PLAY_*` variables.
- **Signing material** (keystore, `.p12`, profile) is covered by [`mobile-signing-secrets.md`](mobile-signing-secrets.md#rotation).

## Troubleshooting

| Symptom | Cause → fix |
|---|---|
| `plan` green, notice *"TestFlight skipped / Google Play skipped"* | Not configured, the build is unsigned or debug-signed, or the artifact expired. The notice says which. |
| `plan` fails *"X is set but Y is not"* | Half a credential pair is set. Set both (or neither). |
| `plan` fails *"only main builds are released"* | The run id given to *Run workflow* is a branch build. Use a `main` run. |
| Play: *"Package not found: com.davidacm.hotdice"* | The app has no first bundle yet, or the service account lacks access. See checklist items 10–11. |
| Play: *"Only releases with status draft may be created on draft app"* | The app is still a draft. Set `PLAY_RELEASE_STATUS=draft`, or roll out the first internal release by hand. |
| Play: *"APK specifies a version code that has already been used"* | That build was already uploaded. Cut a new build. |
| Google auth: *"Permission 'iam.serviceAccounts.getAccessToken' denied"* | The WIF binding or the provider condition does not match (the job must run in `google-play-internal`, in this repository). |
| altool: *"Unable to authenticate (-19209)"* / 401 | Wrong key id/issuer pair, a revoked key, or `ASC_API_KEY_P8` missing its BEGIN/END lines. |
| altool: *"bundle version must be higher"* | That build number was already uploaded. Cut a new build. |
| altool says `--upload-app` is not supported | Apple has removed the deprecated command. Switch `testflight-upload.sh` to `--upload-package` and update its test. |
| `plan` warns *"Approval gate missing"* | The store's environment does not exist or has no required reviewer. Fix it (checklist 1–2). The check fails closed on purpose. |
| *Verify the build reached TestFlight* times out | Apple's processing is slow. See [Release-channel check failed](#release-channel-check-failed--what-a-human-does), step 2. Raise `ASC_PROCESSING_TIMEOUT_SECONDS` if it happens often. |
| *Verify the build is on the internal track* fails | The commit did not land or the release is a draft or halted. See step 3 of the same section. |
| *Happy path on the released .aab* fails | Step 4 of the same section. |
| Upload job stuck in *Waiting* | It needs approval (see step 3). The environment's required reviewer must approve it. |
