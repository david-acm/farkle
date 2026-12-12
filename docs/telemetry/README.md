# Telemetry: saved queries and the workbook

The canonical, repeatable way to read HotDice's Application Insights telemetry (issue #224) for
three jobs: **usage**, **diagnostics** and **performance**.

- **Saved KQL** — one file per question under [`queries/`](queries/). They are the source of truth.
- **Azure Monitor Workbook** — *HotDice telemetry*, provisioned next to the `appi-<prefix>-<env>`
  Application Insights component by [`infra/modules/telemetry-workbook.bicep`](../../infra/modules/telemetry-workbook.bicep).
  The module loads the very same `.kql` files (`loadTextContent`), so the workbook and the saved
  queries cannot drift. `tests/scripts/telemetry-queries.test.sh` (run in `CI - Infra Validate`)
  fails if a query is undocumented, unsourced, or missing from the workbook.

> **Verification status.** Every table, column, event name and property below was checked against
> the code that emits it (the *Source* column and the `// Source:` lines in each file). The queries
> have **not** been run against live Application Insights data — that was not possible from the
> environment they were written in. Treat the first run of each as its acceptance test; the notes
> under [Things to confirm on first run](#things-to-confirm-on-first-run) list the few places where
> the shape of the data depends on a library rather than on this repository.

## How to run them

- **Workbook:** Azure portal → the `appi-…` component → **Workbooks** → *HotDice telemetry*. Pick a
  time range, then a tab (Usage / Diagnostics / Performance).
- **Ad hoc:** Azure portal → the `appi-…` component → **Logs**, paste a `.kql` file. No query filters
  on time — the portal's time picker (or the workbook's *Time range*) does.

## What the application emits today

| Signal (table) | Names / properties | Source |
|---|---|---|
| Server requests (`requests`) | One per HTTP request. `name` is `<METHOD> <route>`, `url`, `resultCode`, `duration` (ms). Game routes: `POST /api/games`, `…/{gameId}/players`, `…/start`, `…/players/{playerId}/rolls`, `/setasides`, `/putbacks`, `/keeps`, `/turns`; `GET /api/games/{gameId}`; `POST /api/feedback`. | `src/WebApp/Telemetry/HotDiceTelemetryExtensions.cs` (`UseAzureMonitor`), `src/HotDice/Features/*/*Endpoint.cs` (routes) |
| PostgreSQL calls (`dependencies`, `type == "postgresql"`) | One per SQL command, correlated to its request by `operation_Id`. | `HotDiceTelemetryExtensions.cs` (`.AddSource("Npgsql")`) |
| Wolverine spans and metrics (`dependencies` / `requests`, `customMetrics` named `wolverine-*`) | The post-commit broadcast hop through the outbox. | `HotDiceTelemetryExtensions.cs` (`.AddSource("Wolverine")`, `.AddMeter("Wolverine")`), `src/HotDice/Application/GameBroadcastHandler.cs` |
| Server and browser exceptions (`exceptions`) | `type`, `problemId`, `outerMessage`; `client_Type == "Browser"` for JavaScript errors. | `HotDiceTelemetryExtensions.cs`; `src/WebApp/Components/App.razor` (JavaScript SDK) |
| UI intents (`customEvents`, `UI.<Action>`) | One per dispatched BlazorState action: `UI.CreateGame`, `UI.JoinPlayer`, `UI.BeginGame`, `UI.RollDice`, `UI.SetDiceAside`, `UI.KeepDice`, `UI.PassTurn`, `UI.RemotePlayerJoined`, `UI.RemoteGameBegan`, `UI.RemoteTableChanged`, `UI.RemoteTurnChanged`, plus housekeeping actions. Properties: `GameId`, `PlayerId`, `turnId`, `Failed`, and `causedByOperationId` on the `Remote*` ones. | `src/HotDice.Ui/Telemetry/UiTelemetryBehavior.cs`, `src/HotDice.Ui/Features/Actions/*.cs` |
| Domain events (`customEvents`, `HotDice.<EventType>`) | One per committed game event, after the commit: `HotDice.GameStarted`, `PlayerJoined`, `GamePlayStarted`, `DiceRolled`, `DiceKept`, `DiceSetAside`, `DiceReturned`, `TurnPassed`, `GameWon`, `PlayerAbandoned`; and one per rejected command under its rule: `HotDice.PlayedOutOfTurn`, `RolledTwice`, `PassedWithoutRolling`, … Properties: the contract below. | `src/HotDice/Application/GameTelemetryHandler.cs`, `GameTelemetry.cs`, `src/HotDice/Features/SliceOutcome.cs`, `DomainEventLogProcessor.cs` |
| Real-time health (`customEvents`, `Realtime.*`) | `Realtime.Connected`, `Reconnecting`, `Reconnected`, `Disconnected`, `LeaveFailed`; `BroadcastReceived` (per broadcast: `messageType`, `transitMs`, `clockOffsetMs`, `clockRttMs`, `causedByOperationId`); `Resynced` (`recovered`, `drift`). Properties: `GameId`, `PlayerId`, `detail`, and `durationMs` on `Reconnected` / `Disconnected`. `UI.Remote*` also carry `applyMs`. | `src/HotDice.Ui/Services/GameHubService.cs`, `src/HotDice.Client/Realtime/BroadcastClock.cs`, `RestoreGameState.cs` — details in [`realtime-signals.md`](realtime-signals.md) |
| Rage clicks (`customEvents`, `UI.RageClick`) | Properties: `clickCount`, `route`, `GameId`. | `src/HotDice.Ui/Layout/FeedbackWidget.razor.cs`, `App.razor` (`window.farkleRageClick`) |
| Page views and browser API calls (`pageViews`, `dependencies` with `client_Type == "Browser"`) | Recorded by the App Insights JavaScript SDK. | `src/WebApp/Components/App.razor` |

All browser telemetry needs `APPLICATIONINSIGHTS_CONNECTION_STRING`; locally nothing is exported.
Ids in telemetry are synthetic (game code, seat number) — never a display name.

## Usage

| Query | Answers | Uses |
|---|---|---|
| [`usage-01-custom-events-by-name.kql`](queries/usage-01-custom-events-by-name.kql) | Which custom events arrive, and how many, hour by hour. | `customEvents` |
| [`usage-02-game-funnel-server.kql`](queries/usage-02-game-funnel-server.kql) | The funnel StartGame → JoinPlayer → BeginGame → RollDice → SetDiceAside → KeepDice → PassTurn, as distinct games per step and percent of games started. | `requests` (command routes) |
| [`usage-03-game-funnel-ui.kql`](queries/usage-03-game-funnel-ui.kql) | The same funnel as the players' browsers saw it, with distinct players per step. | `UI.*` events |
| [`usage-04-per-seat-breakdown.kql`](queries/usage-04-per-seat-breakdown.kql) | What each seat (1 = host, then join order) does: rolls, keeps, turns per game. | `requests` (`{playerId}` route value) |
| [`usage-05-games-and-players-per-day.kql`](queries/usage-05-games-and-players-per-day.kql) | Daily games created, games actually played, active seats. | `requests` |
| [`usage-06-page-views.kql`](queries/usage-06-page-views.kql) | Which pages are viewed, by sessions and users. | `pageViews` |
| [`usage-07-feedback-submissions.kql`](queries/usage-07-feedback-submissions.kql) | Feedback submitted, rejected and failed per day. | `requests` (`POST /api/feedback`) |
| [`usage-08-game-funnel-per-game.kql`](queries/usage-08-game-funnel-per-game.kql) | Each game's funnel — created → joined → began → completed, or abandoned — with its outcome. | `HotDice.*` domain events |
| [`usage-09-game-funnel-rates.kql`](queries/usage-09-game-funnel-rates.kql) | Begin, completion and abandonment rates across games. | `HotDice.*` domain events |
| [`usage-10-domain-events-by-name.kql`](queries/usage-10-domain-events-by-name.kql) | Domain events by name over time (was `dormant-01`). | `HotDice.*` domain events |
| [`usage-11-completion-rate.kql`](queries/usage-11-completion-rate.kql) | Of the games that began, how many reached `GameWon` (was `dormant-02`). | `HotDice.GameStarted` / `GamePlayStarted` / `GameWon` |

## Diagnostics

| Query | Answers | Uses |
|---|---|---|
| [`diagnostics-01-rejected-commands.kql`](queries/diagnostics-01-rejected-commands.kql) | Which commands the server rejects (4xx), how often, in how many games. | `requests` |
| [`diagnostics-02-server-failures.kql`](queries/diagnostics-02-server-failures.kql) | The latest 5xx responses, with the operation id to open the transaction. | `requests` |
| [`diagnostics-03-exceptions.kql`](queries/diagnostics-03-exceptions.kql) | Exceptions by side (server / browser) and type, with an example. | `exceptions` |
| [`diagnostics-04-failed-ui-intents.kql`](queries/diagnostics-04-failed-ui-intents.kql) | UI actions whose handler threw. | `UI.*` events (`Failed`) |
| [`diagnostics-05-realtime-connection-health.kql`](queries/diagnostics-05-realtime-connection-health.kql) | SignalR connects, reconnects and drops, by cause. | `Realtime.*` events |
| [`diagnostics-06-rage-clicks.kql`](queries/diagnostics-06-rage-clicks.kql) | Where players click in frustration. | `UI.RageClick` |
| [`diagnostics-07-connection-health-by-player.kql`](queries/diagnostics-07-connection-health-by-player.kql) | Drops, recoveries, outage lengths and connection lifetimes per player. | `Realtime.*` events (`durationMs`) |
| [`diagnostics-08-missed-broadcast-recoveries.kql`](queries/diagnostics-08-missed-broadcast-recoveries.kql) | Resyncs that recovered a missed broadcast, hour by hour. | `Realtime.Resynced` |
| [`diagnostics-09-rejected-rules.kql`](queries/diagnostics-09-rejected-rules.kql) | Which game rules reject commands, by name. | `HotDice.<Rule>` events |

## Performance

| Query | Answers | Uses |
|---|---|---|
| [`performance-01-request-duration-percentiles.kql`](queries/performance-01-request-duration-percentiles.kql) | p50 / p95 / p99 per endpoint — the issue's canonical query. | `requests` |
| [`performance-02-request-duration-over-time.kql`](queries/performance-02-request-duration-over-time.kql) | p95 per game command, hour by hour. | `requests` |
| [`performance-03-postgres-latency.kql`](queries/performance-03-postgres-latency.kql) | Store and read-model latency: SQL calls per request and their percentiles. | `dependencies` (`postgresql`) |
| [`performance-04-get-game-read.kql`](queries/performance-04-get-game-read.kql) | Latency and miss rate of `GET /api/games/{gameId}`. | `requests` |
| [`performance-05-command-to-other-screens.kql`](queries/performance-05-command-to-other-screens.kql) | Time from a command to the other players' screens updating. | `requests` joined to `UI.Remote*` on `causedByOperationId` |
| [`performance-06-browser-api-calls.kql`](queries/performance-06-browser-api-calls.kql) | API latency as the browser experiences it. | browser `dependencies` |
| [`performance-07-wolverine-messaging.kql`](queries/performance-07-wolverine-messaging.kql) | Wolverine handler time, end-to-end message time, failures, dead letters. | `customMetrics` (`wolverine-*`) |
| [`performance-08-broadcast-transit-latency.kql`](queries/performance-08-broadcast-transit-latency.kql) | Broadcast → receive p50 / p95 per message type, corrected for clock skew. | `Realtime.BroadcastReceived` |
| [`performance-09-broadcast-apply-time.kql`](queries/performance-09-broadcast-apply-time.kql) | Receive → applied p50 / p95 per screen update, on the client's own clock. | `UI.Remote*` (`applyMs`) |

## Where this differs from the issue

Issue #224 was written before two migrations; the queries follow its intent with today's names.

| The issue says | Today | Why |
|---|---|---|
| `Farkle.*` custom events | `HotDice.<EventType>`. | Product rename; the prefix is pinned by `tests/HotDice.WebTests/CrossCutting/DomainEventTelemetryShould.cs`. |
| Funnel from domain events | From domain events (`usage-08`–`usage-11`), and also from the command endpoints (`usage-02`) and `UI.*` intents (`usage-03`). | Domain events re-wired by #242. |
| `Farkle.PlayedOutOfTurn` / `RolledTwice` / `PassedWithoutRolling` | `HotDice.<Rule>` by name (`diagnostics-09`); also 4xx per command (`diagnostics-01`). | Rejections logged by #242. |
| `eventstore.*` + `postgresql` durations | `postgresql` only (`performance-03`). | EventStoreDB is gone; PostgreSQL (Marten) is the only store (ADR 0004). |
| "The eventually-consistent GET" | Plain latency and miss rate (`performance-04`). | `GameState` is an `Inline` snapshot, written in the same transaction as the events — reads are consistent. |

## Known gaps

1. **Marten's own spans and counters are off.** `HotDiceTelemetryExtensions.cs` subscribes to the
   `Marten` source and meter, but `src/HotDice/CritterStackServiceExtensions.cs` does not turn on
   Marten's OpenTelemetry options, so only Npgsql's spans describe the store.

The two gaps this catalogue first listed are closed by #242: server-side domain events are emitted
again (`GameTelemetryHandler`, after the commit) and a rejected command is logged under its rule's
name. The former dormant queries are now `usage-10` and `usage-11`. The real-time signals' own gaps
(the mobile shell sends no client telemetry; an automatic reconnect does not resync) are listed in
[`realtime-signals.md`](realtime-signals.md#known-gaps).

### The domain-event contract

The domain-event queries (and any dashboard built on them) rely on exactly these names, which
`GameTelemetryHandler` produces through `GameTelemetry.Log` (#242).

| What | Value | Defined in |
|---|---|---|
| `customEvents.name` | `HotDice.<EventType>`, where `<EventType>` is the event record's type name without its version: `GameStarted`, `PlayerJoined`, `GamePlayStarted`, `DiceRolled`, `DiceKept`, `DiceSetAside`, `DiceReturned`, `TurnPassed`, `GameWon`, `PlayerAbandoned` | `src/WebApp/Telemetry/DomainEventLogProcessor.cs`, `src/HotDice/Domain/GameAggregate/GameEvents.cs` |
| `customDimensions.EventType` | the same type name | `src/HotDice/Application/GameTelemetry.cs` |
| `customDimensions.GameId` | the integer game code | `GameTelemetry.cs` |
| `customDimensions.PlayerId` | the acting seat; absent for events with no player (`GameStarted`) | `GameTelemetry.cs` (`PlayerIdOf`) |
| `customDimensions.Position` | the event's global sequence; null for a rejection | `GameTelemetry.cs`, `GameTelemetryHandler.cs` |
| `customDimensions.GameEvent` | the destructured event, with player display names dropped | `GameTelemetry.cs` |

The queries read only `name`, `GameId` and `PlayerId`; `usage-11` needs `HotDice.GameStarted`,
`HotDice.GamePlayStarted` and `HotDice.GameWon` specifically. Rejected commands use the same shape,
named after the rule (`HotDice.PlayedOutOfTurn`, …), which `diagnostics-09` reads.

A query for something not yet emitted is named `dormant-NN-…`, kept out of the workbook, and listed
here; when it starts returning rows, rename it to its job prefix, add it to the workbook module and
move its row up — the guard test enforces the rest.

## Things to confirm on first run

- **Request names.** The queries classify commands from `url` (always present) rather than `name`,
  because the exact route text in `name` (for example whether `{gameId:int}` keeps its constraint)
  comes from the OpenTelemetry ASP.NET Core instrumentation.
- **`type == "postgresql"`** is how the Azure Monitor exporter labels Npgsql spans; if
  `performance-03` is empty, run `dependencies | summarize count() by type` to see the label.
- **`wolverine-*` metric names** are Wolverine's own; if `performance-07` is empty, run
  `customMetrics | distinct name`.
- **`performance-05`** mixes the server clock with each browser's clock.

## Changing or adding a query

1. Edit or add the `.kql` file under `queries/`, named `<job>-NN-<what>.kql`, starting with a
   comment that says what it answers and one or more `// Source: <file>` lines.
2. Add its row to the table above and a `kqlItem(...)` to `infra/modules/telemetry-workbook.bicep`.
3. Run `bash tests/scripts/telemetry-queries.test.sh`.
4. Merging to `main` redeploys the workbook (`CD - Infra Deploy (workload)` watches these paths).
