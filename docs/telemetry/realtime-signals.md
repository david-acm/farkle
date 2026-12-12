# Telemetry: domain events and real-time multiplayer signals (#242)

What the server and the shared client emit for the game's real-time, multi-client behaviour, how
each figure deals with having two clocks, and the saved queries that read them. The queries live
under [`queries/`](queries/) next to the issue #224 set and follow the same format
(`<job>-NN-<what>.kql`, a header comment, `// Source:` lines).

> **Verification status.** Emission is proven at the seams by tests: the logged shape
> (`tests/HotDice.Tests/Application/GameTelemetryShould.cs`), the post-commit handler running through
> a Wolverine tracked session against Postgres
> (`tests/HotDice.WebTests/CrossCutting/DomainEventTelemetryHandlerShould.cs`), and the shared client
> connected to the real hub (`tests/HotDice.WebTests/CrossCutting/RealtimeTelemetryShould.cs`).
> **Nothing here has been run against live Application Insights.** Treat the first run of each
> query as its acceptance test.

## Domain events (server)

| Custom event | When | Properties | Source |
|---|---|---|---|
| `HotDice.<EventType>`: `GameStarted`, `PlayerJoined`, `GamePlayStarted`, `DiceRolled`, `DiceKept`, `DiceSetAside`, `DiceReturned`, `TurnPassed`, `GameWon`, `PlayerAbandoned` | Once per event a command **committed**, after the commit. | `EventType`, `GameId`, `PlayerId` (absent for `GameStarted`), `Position` (the event's global sequence), `GameEvent` (the destructured event, with player display names dropped). | `src/HotDice/Application/GameTelemetryHandler.cs`, `GameTelemetry.cs`, `src/WebApp/Telemetry/DomainEventLogProcessor.cs` |
| `HotDice.<Rule>`: `PlayedOutOfTurn`, `RolledTwice`, `PassedWithoutRolling`, `DieNotAvailableToSetAside`, `DieNotSetAside`, `OnlyHostCanStartGame`, `NotEnoughPlayers`, `GameAlreadyInPlay`, `PlayerNotInGame`, `GameNotInPlay` | Once per command the rules **rejected** (the 400). | Same names; `Position` is null, `GameEvent` is `{GameId, PlayerId, Rule}`. | `src/HotDice/Features/SliceOutcome.cs`, `GameTelemetry.LogRejected` |

This is exactly the contract `docs/telemetry/README.md` (issue #224) lists; its former dormant
queries are now live as `usage-10` and `usage-11`.

**How it works.** Every slice endpoint already returns its broadcast notification through
`SliceOutcome`, which now stamps it with the stream versions the command is about to append (from
`GameState.Version`, which Marten keeps on the snapshot). The notifications ride the Marten outbox,
so they are published only after the append commits. `GameTelemetryHandler` handles the same
notifications as `GameBroadcastHandler` (Wolverine runs both in one chain), re-reads exactly that
version range from Marten and logs each event. A rejected command appends nothing, so `SliceOutcome`
cascades a `CommandRejected` instead. StartGame cascades `GameCreated` so `GameStarted` is logged
too. No slice endpoint gained a line of telemetry code; the deciders are untouched.

A snapshot stored before `Version` existed reads back as 0; for those (games already in progress at
deploy time) the first command's range is unknown and is skipped rather than logged wrong.

## Real-time signals (shared client)

All of these are emitted by `src/HotDice.Ui` / `src/HotDice.Client`, which the web app and the
mobile shell share. Ids are the synthetic game code and seat number already sent before this change.

| Custom event | When | New properties (all values are numbers, booleans or fixed names) |
|---|---|---|
| `Realtime.BroadcastReceived` | Each SignalR broadcast that reaches a client. | `messageType` (the hub message name), `causedByOperationId` (the trace id, already sent on `UI.Remote*`), `transitMs`, `clockOffsetMs`, `clockRttMs`, plus `GameId`, `PlayerId`. |
| `Realtime.Reconnected` | Auto-reconnect succeeded. | `durationMs`: how long the player was cut off. |
| `Realtime.Disconnected` | The connection closed. | `durationMs`: how long that connection lasted. |
| `Realtime.Resynced` | The reconcile after joining the hub (#236). | `recovered` (`true`/`false`), `drift` (which of `phase` (lobby or play), `currentPlayer`, `turn`, `roster`, `winner` were stale). |
| `UI.Remote*` (existing) | A broadcast was applied. | `applyMs`: receive → applied, on the client's own clock. |

**Privacy inventory.** The new fields above are the complete list. None is an identifier beyond the
`GameId`/`PlayerId`/trace id already sent; none is text a player typed; no display name, password or
token is involved. The hub's new `ServerTime` method returns only the server's clock.

### Clock skew

Broadcast→receive latency spans two clocks, and a browser's or phone's clock can be seconds off, so
`receivedAt − sentAt` would be wrong by the whole offset. Instead:

1. The server stamps each broadcast with its own send time, as a `sentAtMs` property inside the
   payload. It is deliberately not another SignalR argument: a client built before this change (a
   web tab left open across a deploy, an installed app) binds exactly two arguments, and SignalR
   drops a message whose arguments do not bind, whereas an unknown JSON property is simply ignored.
   `RealtimeTelemetryShould.StillDeliverBroadcastsToAClientBuiltBeforeTheSendTimeExisted` pins that.
2. On every connect and reconnect the client calls the hub's `ServerTime` three times and keeps the
   tightest sample: `offset = serverTime − (sent + received) / 2` (the NTP estimate). The true offset
   is within ±RTT/2 of it.
3. `transitMs = receivedAt + offset − sentAt`, reported with `clockRttMs` so a query can drop loose
   samples (`performance-08` keeps those with RTT ≤ 500 ms). Negative results inside the uncertainty
   are clamped to 0.
4. The client half, `applyMs`, is measured on the client's own monotonic clock, so it needs no
   correction. Broadcast→render = `transitMs` + `applyMs` (the re-render follows the apply).

`performance-05-command-to-other-screens.kql` (issue #224) still mixes clocks; `performance-08` is the
skew-corrected figure.

## Saved queries

| Query | Answers | Issue #242 acceptance |
|---|---|---|
| [`performance-08-broadcast-transit-latency.kql`](queries/performance-08-broadcast-transit-latency.kql) | Broadcast→receive p50 / p95 per message type, skew-corrected. | Broadcast→render latency |
| [`performance-09-broadcast-apply-time.kql`](queries/performance-09-broadcast-apply-time.kql) | Receive→applied p50 / p95 per UI update. | Broadcast→render latency |
| [`diagnostics-07-connection-health-by-player.kql`](queries/diagnostics-07-connection-health-by-player.kql) | Connects, drops, recoveries, outages and connection lifetimes per player. | Connection health by `playerId` |
| [`diagnostics-08-missed-broadcast-recoveries.kql`](queries/diagnostics-08-missed-broadcast-recoveries.kql) | Resyncs that recovered a missed broadcast, hour by hour. | Missed-broadcast recoveries |
| [`diagnostics-09-rejected-rules.kql`](queries/diagnostics-09-rejected-rules.kql) | Which rules reject commands, by name. | (domain-event telemetry) |
| [`usage-08-game-funnel-per-game.kql`](queries/usage-08-game-funnel-per-game.kql) | Each game's funnel and outcome (completed / abandoned / idle-abandoned / in play / lobby). | Funnel per game |
| [`usage-09-game-funnel-rates.kql`](queries/usage-09-game-funnel-rates.kql) | Begin, completion and abandonment rates across games. | Funnel per game |

Each is also catalogued in [`README.md`](README.md) and shown in the *HotDice telemetry* workbook
(`infra/modules/telemetry-workbook.bicep`); `tests/scripts/telemetry-queries.test.sh` keeps the three in step.

## Known gaps

- **Mobile shell sends no browser telemetry.** Its page has no Application Insights SDK or
  `farkleTelemetry` helper, so every client event above is dropped inside the app: `UiTelemetry`
  catches the failed JavaScript call and carries on (the game is unaffected). Sending telemetry from
  the app would change the store privacy declarations, so it is deliberately left out.
- **An automatic reconnect does not resync.** `GameHubService` re-joins the group on `Reconnected`
  but does not re-fetch the snapshot, so a broadcast missed during a short outage is neither healed
  nor counted. Only the connect/rejoin path (#236) is measured.
- **Abandonment is partly inferred.** A player who leaves with the abandon command (#392) is recorded
  as `HotDice.PlayerAbandoned`; one who just closes the app is not, so the funnel also counts a game in
  play with no event for 30 minutes as abandoned (idle). `Realtime.Disconnected` with a non-`clean`
  detail shows who dropped.
