# Store listing assets

Everything the App Store and Google Play consoles ask for, **versioned here before any console work**
so a listing can be rebuilt, reviewed in a pull request and diffed over time. The console is a place
to paste into, never the source of truth.

- **`manifest.json`** — one entry per console field: where the file is, the store's limit, who
  supplies it, and its status. Machine-checked.
- **`play/`**, **`appstore/`** — per-store text (and, when they exist, images), one folder per locale.
  The text file names follow the layout fastlane's `supply` and `deliver` tools use, so issue #340 can
  adopt either without renaming.
- **`legal/`** — the privacy-policy text both stores link to.

The console steps that consume these files are in [`../docs/store-testing-tracks.md`](../docs/store-testing-tracks.md);
the overall order is in [`../docs/store-readiness.md`](../docs/store-readiness.md).

## Check it

```bash
bash tests/scripts/store-assets.test.sh
```

Needs only `python3`. It fails if a text is over its store limit, an image is not an accepted pixel
size or has an alpha channel where the store forbids one, a console-required field has no manifest
entry, a file under `assets/` is not listed, a screenshot folder holds anything but `.png` files, a
placeholder's file has appeared without its status being updated, an asset marked `ready` still
contains an unfilled `<PLACEHOLDER>`, the two stores' privacy URLs differ, store text uses a name the naming decision excludes, or the manifest's app id and
display name drift from `src/HotDice.Shell/HotDice.Shell.csproj`. It is not wired into CI yet (none of
the `tests/scripts/*.test.sh` scripts are) — run it before pasting anything into a console.

## Status of every asset

| Status | Meaning |
|---|---|
| `ready` | Final. Safe to upload. |
| `draft` | The file exists and passes the checks, but the owner has not reviewed it. **All text is `draft` today.** |
| `placeholder` | **No file yet.** The manifest records the exact required size and who supplies it. **All images are `placeholder` today.** |

### What is still to be supplied

| Asset | Exact requirement | Who supplies it |
|---|---|---|
| App icon — `appstore/images/icon-1024.png` | 1024 × 1024 PNG, square, opaque (no alpha), corners not pre-rounded | **Owner** — final brand art. The shell currently ships the .NET template icon (`src/HotDice.Shell/Resources/AppIcon/`); replacing it there is a follow-up shell change once the art exists |
| Play icon — `play/images/icon-512.png` | 512 × 512, 32-bit PNG (alpha allowed), ≤ 1024 KB | **Owner** — same artwork, exported at 512 |
| Play feature graphic — `play/images/feature-graphic-1024x500.png` | 1024 × 500 PNG, no alpha | **Owner** |
| Play phone screenshots — `play/images/phone-screenshots/` | 1080 × 1920 PNG, portrait, no alpha; this repo wants at least 3 (the store needs 2 to publish and allows 8) | Device evidence loop, then the owner picks |
| Play 7-inch tablet — `play/images/tablet-7-screenshots/` | 1200 × 1920 PNG; 4–8 files (optional to publish) | Device evidence loop |
| Play 10-inch tablet — `play/images/tablet-10-screenshots/` | 1600 × 2560 PNG; 4–8 files (optional to publish) | Device evidence loop |
| iPhone, large display — `appstore/images/iphone-large-screenshots/` | 1320 × 2868 (or 1290 × 2796, 1260 × 2736) PNG, no alpha; this repo wants at least 3 (the store accepts 1–10) | Device evidence loop |
| iPhone, medium display — `appstore/images/iphone-medium-screenshots/` | 1206 × 2622 (or 1179 × 2556) PNG, no alpha; this repo wants at least 3 (the store accepts 1–10) | Device evidence loop |
| iPad 13-inch — `appstore/images/ipad-13-screenshots/` | 2064 × 2752 (or 2048 × 2732) PNG, no alpha; this repo wants at least 3 (the store accepts 1–10) | Device evidence loop — **or** remove iPad from the shell's `UIDeviceFamily` (owner decision) |
| `<LEGAL_NAME>`, `<PUBLISHER_NAME>`, `<SUPPORT_EMAIL>`, `<EFFECTIVE_DATE>`, `<OWNER_DECISION_AUDIENCE>`, `<OWNER_DECISION_RETENTION>` | Text placeholders in `appstore/en-US/copyright.txt` and `legal/privacy-policy.md` | **Owner** |

When an asset lands: add the file at the listed path and change its `status` in `manifest.json` in the
same commit. The check fails if a placeholder's file exists, so the manifest cannot quietly go stale.

Art constraints that come from the compliance runbooks: **nothing that reads as a children's product**
and **no casino imagery, chips, cash or betting language** (`docs/play-content-rating.md`).

## Screenshots — why they are placeholders, and how to make them

Store screenshots must show the real app running on a device. They cannot be produced in a Linux
container, and the issue calls them out as depending on the shared game UI rendering in the shell
(issue #348). Do **not** substitute browser captures of the website: they lack the device's status bar
and safe areas and are not the product being reviewed.

1. Boot the backend with scripted dice (`Dice:Scripted=true`, as the device gate does) so every
   capture shows a good roll.
2. Run the device happy path (`tests/scripts/device-happy-path.sh`, see `docs/mobile-device-testing.md`)
   on a simulator or emulator **of the right class**, or drive the app by hand:
   - iPhone large: an iPhone Pro Max-class simulator; iPhone medium: an iPhone Pro-class simulator;
     iPad: a 13-inch iPad simulator. Capture with `xcrun simctl io booted screenshot <file>.png`.
   - Android: emulators configured at 1080 × 1920, 1200 × 1920 and 1600 × 2560. Capture with
     `adb exec-out screencap -p > <file>.png`.
3. Strip any alpha channel (simulator PNGs can carry one), name the files `01-…png`, `02-…png` in
   listing order, and run the check.

**Shot list** (the same five on every device class, in this order):

| # | File prefix | What it shows |
|---|---|---|
| 1 | `01-roll` | Mid-turn, six dice just rolled, scoring dice visible |
| 2 | `02-select` | Dice selected with the live selection score showing |
| 3 | `03-scoreboard` | A multiplayer game with several named players on the scoreboard |
| 4 | `04-lobby` | The lobby with the game code to share — **only once the lobby's Share button and QR code work inside the app** (they do not today; see `docs/app-store-privacy-and-age-rating.md`, section 3). Until then capture the scoring page instead |
| 5 | `05-win` | The winner banner |

Use obviously fictional player names in screenshots (Alice, Bob, Carol), never real people's.

## Changing listing copy

Edit the text file, run the check, open a PR. Keep the two stores' descriptions in step unless there
is a reason to differ — today `appstore/en-US/description.txt` and `play/en-US/full_description.txt`
are identical. Rules that are easy to break:

- Do not add the word excluded by the naming decision in `docs/app-identity.md`, or competitor names.
- Do not promise what the app does not do (offline play, accounts, leaderboards).
- "Free, no ads, no purchases" is a claim reviewers check — remove it the day it stops being true.
- Apple's keywords limit is 100 **bytes**; stay ASCII.

## Requirements — where the numbers came from

Checked on 2026-12-12 (`requirementsCheckedOn` in the manifest).

- **Apple** — fetched from the official pages: screenshot specifications
  <https://developer.apple.com/help/app-store-connect/reference/screenshot-specifications>, metadata
  limits <https://developer.apple.com/help/app-store-connect/reference/platform-version-information/>,
  icon guidance <https://developer.apple.com/design/human-interface-guidelines/app-icons>.
- **Google** — from search excerpts of the official pages (the pages could not be opened from the
  authoring environment): graphic assets <https://support.google.com/googleplay/android-developer/answer/9866151>,
  listing text <https://support.google.com/googleplay/android-developer/answer/9859152>.

Not confirmed, and therefore conservative choices rather than store rules: Google's exact tablet
screenshot dimensions and maximum aspect ratio (the sizes above sit inside the confirmed 320–3840 px
per-side limits); an explicit Apple "no alpha" rule for the icon (the manifest forbids alpha anyway —
an opaque icon is always accepted). Apple has announced that screenshots for a new foldable iPhone
size will be required from April 2027 for apps built with the iOS 27.1 SDK; add an entry then.
