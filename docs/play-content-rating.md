# Google Play — content rating and the other "App content" declarations

> ⚠️ **Legal declarations made in the owner's name.** Misrepresenting an app's content "may result in
> removal or suspension". The answers below are a **proposed draft**; the owner reviews, corrects and
> signs off before submitting. An agent or contributor must never submit these forms.

| | |
|---|---|
| **Who** | Owner |
| **Cost** | None |
| **Lead time** | 30 minutes. The rating certificate arrives by email immediately. An app without a rating cannot be published. |
| **Console** | Play Console → HotDice → **Policy and programs → App content** |

## Prerequisites

- The app exists in Play Console — [`play-app-signing.md`](play-app-signing.md).
- The privacy policy URL is live — [`privacy-policy-and-support.md`](privacy-policy-and-support.md).
  (Google requires Ads, App access and Privacy policy to be completed before Target audience.)
- You have played the build being submitted. Rate what the app **is**, not what is planned.

## 1. Content rating (IARC questionnaire)

One questionnaire produces a rating from each regional authority (ESRB, PEGI, USK, ClassInd and
others). An authority may override its rating; the certificate email carries the appeal link.

| Step | Proposed answer | Why |
|---|---|---|
| Contact email | The owner's developer contact address | IARC sends the certificate here |
| Category | **Game** | |
| Violence, blood, fear | **No** | Dice on a table |
| Sexuality, nudity | **No** | |
| Language (profanity, crude humour) | **No** in the app's own content | See user interaction below — player-typed names are not app content, they are declared as interaction |
| Controlled substances (alcohol, tobacco, drugs) | **No** | |
| Gambling: real-money gambling, or cash/prize payouts | **No** | No money, stakes or prizes anywhere in the game |
| Gambling: **simulated** gambling (casino games, betting with virtual currency) | **No** — ⚠️ read the question's own wording | HotDice has **no betting or wagering of any kind**, real or virtual: players roll for points and there is no currency, chips, stake or payout. It is a dice *scoring* game, not a casino game. If the questionnaire's wording asks about "dice games" irrespective of betting, stop and answer what it literally asks |
| Users can interact or exchange content | **Yes** | Real-time multiplayer; each player's typed display name is shown to everyone in the game (and to anyone else who has the game code). There is **no chat** and no way to send free text to another player |
| Shares the user's current location with other users | **No** | |
| Allows purchase of digital goods | **No** | |
| Unrestricted internet / browser | **No** | The About page links to GitHub, which opens in the system browser |

Expected outcome: the lowest band from each authority (for example ESRB Everyone, PEGI 3), with a
"Users Interact" notice. If the result is higher, re-read your answers before accepting it — do not
edit answers merely to lower a rating.

## 2. Target audience and content

| Question | Proposed answer | Why |
|---|---|---|
| Target age groups | **13–15, 16–17, 18 and over** — the owner decided HotDice is a general-audience game not directed at children under 13 (#341; [`privacy-policy-and-support.md`](privacy-policy-and-support.md)) | This answer and the privacy policy's Children section are one decision and must agree. **Do not tick any under-13 group**: that brings the app under the Families Policy (restrictions on identifiers and data from children, and a neutral age screen for mixed audiences), which HotDice has not been built or reviewed for |
| Could the store listing unintentionally appeal to children? | **No** — and keep it true | The final icon and feature graphic must not look like a children's product (no cartoon mascots aimed at young children). Google can reject on listing art alone even when 13+ is declared. This is a constraint on the art in `assets/` |

## 3. The remaining App content declarations

| Declaration | Proposed answer | Why |
|---|---|---|
| Privacy policy | `https://hotdice.davidacm.dev/privacy` | `assets/play/en-US/privacy_url.txt` |
| Ads | **No, my app does not contain ads** | No ad SDK; misdeclaring is itself a violation |
| App access | **All functionality is available without special access** | No login. Add a reviewer note anyway: *"Multiplayer dice game, no login. On the home screen type any name, tap **Start New Game**, then tap **Start the game** in the lobby — one player is enough to play a full game. To see multiplayer, join the shown six-digit game code from a second device."* (A game can begin with one player: `HasMinimumPlayers.Minimum` in `src/HotDice/Domain/GameAggregate/GameValidator.cs`.) |
| Data safety | See [`play-data-safety.md`](play-data-safety.md) | |
| Government apps | **No** | |
| Financial features | **None** | |
| Health | **No health features** (every app must answer) | |
| News | **Not a news app** | |
| Advertising ID | **No** — the app does not use an advertising ID | No ad or analytics SDK in the shell; the manifest does not declare `com.google.android.gms.permission.AD_ID`. ⚠️ Re-check the merged manifest of the release build if a dependency is ever added |

Play's console lists exactly which declarations are outstanding for the app; if it shows one not in
this table, it is new since this was written — answer it and add a row here.

## Gambling policy check

Google's real-money gambling policy targets apps that let users "wager, stake or participate using
real money" for prizes of real-world value, and it restricts simulated *casino* content that steers
users to real-money gambling. HotDice has no wagering, no prizes and no casino theming. Keep it that
way in the listing: **no casino imagery, no chips or cash in screenshots or the feature graphic, and
no words such as "bet", "jackpot" or "win big"** in the copy.

## Steps

1. Complete each section in the console using the tables above.
2. **Stop** before the final submit of the questionnaire. Fill in the sign-off row in
   [`store-readiness.md`](store-readiness.md).
3. Submit after sign-off. File the IARC certificate email with the owner's records.

## Verify

- App content shows every declaration as completed.
- The IARC certificate lists the expected ratings.

## When to redo this

Adding chat or any player-to-player text, ads, purchases, a wagering or virtual-currency mechanic, or
changing the target age groups.

## What depends on this

- Any release beyond internal testing ([`store-testing-tracks.md`](store-testing-tracks.md)).
- Apple's age rating should be answered consistently ([`app-store-privacy-and-age-rating.md`](app-store-privacy-and-age-rating.md)).

## Sources

Checked 2026-12-12 from search excerpts of Google's official pages (not full-page reads).

- Content ratings: <https://support.google.com/googleplay/android-developer/answer/9859655>, <https://support.google.com/googleplay/android-developer/answer/9898843>
- App content declarations: <https://support.google.com/googleplay/android-developer/answer/9859455>
- Target audience / Families: <https://support.google.com/googleplay/android-developer/answer/9867159>, <https://support.google.com/googleplay/android-developer/answer/9893335>
- Real-money gambling policy: <https://support.google.com/googleplay/android-developer/answer/9877032>

**Not confirmed:** the literal wording of the IARC questions (the questionnaire is only visible inside
the console), whether a non-wagering dice game is ever classed as "simulated gambling" by an
authority, and whether Financial features and Advertising ID are mandatory for every app. The tables
give topics and proposed answers; the console's wording wins.
