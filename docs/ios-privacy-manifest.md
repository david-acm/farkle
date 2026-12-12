# iOS privacy manifest (`PrivacyInfo.xcprivacy`)

Apple rejects uploads whose use of "required reason" APIs is not declared in a privacy manifest inside
the app bundle, and ADR 0008 flags a missing or incomplete manifest as a common rejection cause for
Blazor Hybrid apps. HotDice **already ships one**; this runbook is how to keep it true and how to
prove it is in the bundle.

| | |
|---|---|
| **Who** | A developer changes the file; the owner signs off the data declaration |
| **Cost** | None |
| **Lead time** | Minutes; verification needs a macOS build (`CD - Mobile Device Builds`) |
| **File** | `src/HotDice.Shell/Platforms/iOS/Resources/PrivacyInfo.xcprivacy` |

## What is there today

The file is the .NET MAUI template's minimum — the three API categories the .NET runtime and base
class library always use:

| `NSPrivacyAccessedAPIType` | Reason | Meaning |
|---|---|---|
| `NSPrivacyAccessedAPICategoryFileTimestamp` | `C617.1` | File timestamps inside the app's own container |
| `NSPrivacyAccessedAPICategorySystemBootTime` | `35F9.1` | Measuring elapsed time between events in the app |
| `NSPrivacyAccessedAPICategoryDiskSpace` | `E174.1` | Checking for enough disk space to write files |

These match Microsoft's current guidance exactly. `NSPrivacyAccessedAPICategoryUserDefaults` (`CA92.1`)
is commented out, which is correct **today**: the shell does not use MAUI `Preferences` or
`NSUserDefaults`. (The game keeps its state in the WebView's own web storage, which is not that API.)

## What is not there yet — the gap to close before the first App Store submission

The manifest has four top-level keys; today only `NSPrivacyAccessedAPITypes` is present.

| Key | State | Proposed value |
|---|---|---|
| `NSPrivacyTracking` | absent | `false` — the app does no tracking |
| `NSPrivacyTrackingDomains` | absent | empty array (required to be empty when tracking is `false`) |
| `NSPrivacyCollectedDataTypes` | absent | One entry per row of the App Privacy label in [`app-store-privacy-and-age-rating.md`](app-store-privacy-and-age-rating.md), each with `NSPrivacyCollectedDataTypeLinked = false`, `NSPrivacyCollectedDataTypeTracking = false` and its purposes |
| `NSPrivacyAccessedAPITypes` | present | unchanged |

Apple does not say in so many words that the manifest and the label must match, but Xcode's privacy
report is built from the manifest and Apple tells developers to refer to it when filling in the label
— so treat them as one declaration in two places.

**This change was deliberately not made under issue #341**, for two reasons: the file is shell source
code (this issue is runbooks and assets), and the values depend on the ⚠️ owner decisions in the
label runbook (Device ID, Coarse Location, linked or not). Make it in the PR that prepares the first
App Store submission, after those decisions are signed off. The exact dictionary keys and the allowed
`NSPrivacyCollectedDataType…` / purpose strings are listed in Apple's "Describing data use in privacy
manifests" (linked below) — **copy the strings from that page, do not guess them**; an unknown value
is silently ignored.

## Steps (whenever the shell changes)

1. **Did the change add a NuGet package, a native binding or a new platform API to
   `src/HotDice.Shell`?** If not, stop — nothing to do.
2. If it uses MAUI `Preferences`, `SecureStorage` backed by user defaults, or `NSUserDefaults`
   directly: uncomment the `UserDefaults` block (`CA92.1` — "access user defaults in just your app").
3. If it added a third-party SDK: check that the SDK ships its own privacy manifest. A **statically
   linked** binding's manifest is not merged automatically — its entries must be copied into ours by hand.
4. If it changed what data leaves the device: update the inventory in
   [`privacy-policy-and-support.md`](privacy-policy-and-support.md) first, then
   `NSPrivacyCollectedDataTypes`, then both store declarations.
5. Use only reason codes that are literally true of the app. A reason that does not describe the
   real use is a misdeclaration, not a formality.

## Verify — the file is really in the bundle

The device build is the only place this can be proven (a Linux runner cannot build the iOS head).

1. Download the `hotdice-ios-<version>` artifact from a **signed** `CD - Mobile Device Builds` run (the
   iOS job publishes an `.ipa` only when the signing secrets are set; an unsigned run builds for the
   simulator and uploads no `.ipa`).
2. ```bash
   unzip -l *.ipa | grep -i PrivacyInfo.xcprivacy
   ```
   Expect `Payload/<app name>.app/PrivacyInfo.xcprivacy` — at the **root** of the `.app`, not in a
   subfolder.
3. ```bash
   unzip -p *.ipa 'Payload/*.app/PrivacyInfo.xcprivacy' | plutil -lint -
   ```
   (macOS) confirms it is a valid property list.
4. After the first TestFlight upload, watch the owner's inbox: Apple emails a warning listing any
   undeclared required-reason API. Since 1 May 2024 such uploads "aren't accepted by App Store
   Connect". An email means a step above was missed.

> **Where the file sits.** Microsoft's instructions for an *existing* app put the file at
> `Platforms/iOS/PrivacyInfo.xcprivacy` with an explicit `<BundleResource … LogicalName="PrivacyInfo.xcprivacy" />`
> item. This project has it at `Platforms/iOS/Resources/PrivacyInfo.xcprivacy` with no explicit item,
> which is how the MAUI project template lays it out (files under `Platforms/iOS/Resources` are bundle
> resources, placed at the bundle root). **This has not been verified from the authoring environment**
> — step 2 above is the check. If the file turns out to be missing or nested, add the explicit
> `BundleResource` item from Microsoft's page.

## What depends on this

- Every TestFlight and App Store upload (issue #340).
- The App Privacy label in `app-store-privacy-and-age-rating.md`.

## Sources

- Microsoft, *Apple privacy manifest* for .NET MAUI — fetched in full on 2026-12-12:
  <https://learn.microsoft.com/dotnet/maui/ios/privacy-manifest>
- Apple, privacy manifest files (top-level keys): <https://developer.apple.com/documentation/bundleresources/privacy-manifest-files>
- Apple, describing use of required reason API (codes, enforcement date): <https://developer.apple.com/documentation/bundleresources/describing-use-of-required-reason-api>
- Apple, describing data use in privacy manifests (collected-data-type strings): <https://developer.apple.com/documentation/bundleresources/describing-data-use-in-privacy-manifests>

Not confirmed: the `ITMS-91053` code that Apple's warning email is commonly reported to carry.
