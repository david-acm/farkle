# Play App Signing

Google holds the **app signing key**; our CI signs each bundle with an **upload key**. If the upload
key is lost or leaked it can be replaced without re-publishing the app — which is why the keystore in
[`mobile-signing-secrets.md`](mobile-signing-secrets.md) is an *upload* key and not the app's identity.

| | |
|---|---|
| **Who** | The repository owner (console) |
| **Cost** | None |
| **Lead time** | Minutes; an upload-key reset takes longer (Google reviews the request) |

## Prerequisites

- An active Play Console account — [`google-play-enrollment.md`](google-play-enrollment.md).
- The application id is final — [`app-identity.md`](app-identity.md). **It cannot be changed after the first upload.**
- The upload keystore exists and its four values are GitHub secrets (`ANDROID_KEYSTORE_BASE64`,
  `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD`) —
  [`mobile-signing-secrets.md`](mobile-signing-secrets.md). The keystore and passwords are also in the
  owner's password manager, never in the repo.
- A **signed** `.aab` from the `CD - Mobile Device Builds` workflow (the `hotdice-android-<version>` artifact).
  Confirm the run did not print the "Unsigned build" warning.

## Steps

1. Play Console → **Create app**. App name `HotDice` (see `assets/play/en-US/title.txt` for the listing
   title), default language English (United States), **Game**, **Free**. Accept the declarations.
2. Open **Test and release → Testing → Internal testing → Create new release**.
3. When asked about app integrity, keep the default: **Google generates and manages the app signing
   key**. Play App Signing is required for new apps because they must be published as app bundles, so
   there is no opt-out to choose — just do not pick "use an existing key".
4. Upload the signed `.aab` **by hand**. This first upload has two permanent effects:
   - the key that signed it becomes the app's **upload key**;
   - the package name `com.davidacm.hotdice` is bound to this app for good.

   It is also required before automation can work: the Play Developer API "can only … make changes to
   an existing app (that has at least one APK uploaded)". `CD - Mobile Store Release` (`mobile-store-release.md`) takes over from the
   second upload onwards.
5. Save the release as a draft or roll it out to internal testing
   ([`store-testing-tracks.md`](store-testing-tracks.md)).
6. Open the **Play app signing** page (under **Test and release → Setup → App signing**; newer consoles
   also reach it from **Protected with Play → Play Store distribution**). Note the SHA-256 fingerprints
   of the **App signing key certificate** and the **Upload key certificate**. They are not secrets.
   Nothing in HotDice needs them today; any future provider that pins a certificate (sign-in, maps,
   deep-link verification) must be given the **app signing** fingerprint, not the upload one.

## Verify

- The Play app signing page shows two different certificates (app signing ≠ upload).
- The upload certificate's SHA-256 matches the keystore:
  `keytool -list -v -keystore hotdice-upload.keystore -alias hotdice` (run locally; do not paste the
  output anywhere but your own notes).
- A second `.aab` built by CI uploads without a "signed with the wrong key" error.

## If the upload key is lost or leaked

1. Generate a new keystore as in `mobile-signing-secrets.md`.
2. Export its certificate: `keytool -export -rfc -keystore <new>.keystore -alias hotdice -file upload_certificate.pem`.
3. Play app signing page → **Request upload key reset**, attach the `.pem`.
4. When Google confirms, replace the four `ANDROID_*` secrets and re-run `CD - Mobile Device Builds`.

The app signing key, and therefore every installed copy of the app, is unaffected.

## What depends on this

- [`play-publisher-service-account.md`](play-publisher-service-account.md) — the CI publisher identity
  is granted access to *this* app, so the app must exist first.
- Issue #340 — CI uploads only work after the manual first upload in step 4.

## Sources

Checked 2026-12-12 from search excerpts of Google's official pages (not full-page reads).

- Play App Signing, upload key reset: <https://support.google.com/googleplay/android-developer/answer/9842756>
- "Play App Signing is required for new apps": <https://developer.android.com/guide/app-bundle/faq>
- First upload must be manual: <https://developers.google.com/android-publisher/edits>

Not confirmed: the exact console menu path to the Play app signing page (Google has moved it at least
once), so step 6 gives both.
