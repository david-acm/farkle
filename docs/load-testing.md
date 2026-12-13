# Load and stress testing

Issue #423 asks where HotDice's deployed shape breaks: one Container Apps replica (0.5 vCPU, 1 GiB,
`maxReplicas: 1`), a Burstable `Standard_B1ms` Postgres, and an in-memory SignalR hub. This page
covers the scenarios, how to run them, the **proposed** SLOs and how to read a run.

The runner is [`tests/HotDice.LoadTests`](../tests/HotDice.LoadTests/README.md). That README has the
local quickstart and every option.

## Status

| Item | State |
|---|---|
| Runner (NBomber, Kiota client + `/hubs/game`), S1–S6 | Done |
| Client-side broadcast transit (`BroadcastClock`), p50/p95 per message type | Done |
| Production guard (fails closed), load-data tagging, `cleanup.sql` | Done |
| `Ops - Load Test` workflow (`load-test.yml`, manual only) | Done |
| **Baseline on a production-sized environment** | **Not run.** It needs the dev workload provisioned and costs money; the owner decides when |
| **SLOs confirmed** | **No: the thresholds below are proposals** until the baseline exists |

## Who runs it and what must be true first

- Anyone with access to the repository's Actions can start `Ops - Load Test`. A production target
  also needs a reviewer on the `load-test-production` environment.
- The target runs with **`Dice:Scripted=true`**. Without it a roll can have no scoring die, and the
  virtual player's keep is rejected, so the game script fails.
- The target is **allow-listed for load** (`LOAD_ALLOWED_HOSTS`) and is **not production**, unless
  the run is deliberate (see the guard below).
- The target is ready: the workflow waits on `/health/ready` like the post-deploy smoke.

## Scenarios

A virtual game is the shape the issue gives: create, 2–4 players connect to `/hubs/game` and join,
the host begins, then each player plays `--turns` turns (roll → set-aside → keep → pass, with a
put-back and a `GET /api/games/{id}` about one turn in five each), with 1–3 s of think time between
actions. Then the players abandon until the game is over (which also exercises #392). One NBomber
"copy" plays games back to back, so the number of copies is the number of concurrent games.

| # | Scenario | Shape in the runner | Watch for |
|---|---|---|---|
| S1 | Steady | `--games` copies for `--duration` (15m) | Baseline p95 and error rate |
| S2 | Ramp to break | `--ramp-step` more games every minute up to `--max-games`, then hold for `--duration` (2m) | The minute a threshold trips, and what tripped first |
| S3 | Spike | From idle to `--spike-factor` × `--games` within 30 s, hold `--duration` (2m), back to `--games` within 30 s, then 2 minutes of recovery | 5xx, reconnect storms, recovery time |
| S4 | Soak | `--games` copies for `--duration` (2h); pick 60–70 % of the S2 capacity | Memory growth, pool or connection leaks, outbox backlog |
| S5 | Hot stream | `--writers` copies on one four-seat game: half the time the player in turn double-taps a legal command, half the time a player out of turn tries one | #310 retries exhausted (500s), the 400 mix, stream consistency |
| S6 | Read mix | S1 plus `--readers` copies paging `GET /api/games/history` | The history read model's cost under write load |

S2 does not stop by itself when a threshold trips: it runs the whole ramp, and the capacity is read
off NBomber's per-interval timeline in the HTML report. Stopping early is a possible follow-up.

### The S5 consistency check

Every accepted command appends at least one event, so the stream versions in accepted responses
must all differ: a repeated version means an append was lost or duplicated. After the run, a fresh
`GET /api/games/{id}` must return the highest version any accepted response reported. A hot game that
reaches the winning score is replaced by a new one, and each game is checked on its own.

The roll and pass endpoints have no 400 mapping in the generated client, so their rejections are
counted as a bare `400`. The other endpoints' rejections carry the rule name (`PlayedOutOfTurn`, …).
The full breakdown by rule is in telemetry (`diagnostics-09-rejected-rules.kql`).

## Running it

Locally: the quickstart in the [runner README](../tests/HotDice.LoadTests/README.md).

In CI: **Actions → Ops - Load Test → Run workflow**, with the target URL and the scenario. It:

1. builds the runner, then waits for `/health/ready` (`.github/scripts/wait-ready.sh`);
2. runs the scenario and fails only if the run could not start (bad options, guard, readiness);
3. writes `summary.md` to the run's step summary;
4. uploads the report folder as `load-report-<run_id>` (HTML/CSV/MD reports, `transit.csv`,
   `load-games.txt`).

It never runs on a pull request and has no schedule. A weekly S1 + S5 run against dev is a
follow-up, once there is a baseline to compare against.

**Cost.** Keep runs under about an hour, except an opt-in soak. The budget is 50 a month, and App
Insights ingestion grows with load: each server request, each Marten version-conflict log line (see
the first local findings) and each browser event is a row. Headless load clients send no browser
telemetry.

## Safety guard

The guard **fails closed**. It decides in this order:

1. **Production is refused** unless `--allow-production true` is passed, even if the host is also
   allow-listed. Production is:
   - the live app, `ca-hotdice-web-dev.bluetree-017e5a60.eastus2.azurecontainerapps.io`. It is named
     "dev" (`infra/env/dev.bicepparam`), so no naming rule could find it, and it is listed in
     `ProductionGuard.KnownProductionHosts`;
   - any host in `--production-hosts` / `LOAD_PRODUCTION_HOSTS` (for example a custom domain);
   - any host whose first label ends in `-prod`.
2. **Loopback is allowed** (`localhost`, `127.0.0.0/8`, `::1`), for the local quickstart.
3. **Any other host is refused** unless it is allow-listed for load with `--allowed-hosts` /
   `LOAD_ALLOWED_HOSTS`. That covers every other `*.azurecontainerapps.io` host and any private IP.
   Name the ephemeral environment built for the test there. `--allow-production true` also lets an
   unlisted host through.

In the workflow, set the repository variable `LOAD_ALLOWED_HOSTS` to the test environment's host.
`allow_production: true` adds a job on the reviewer-gated `load-test-production` environment, so a
second person approves before any load starts. That environment does not exist yet; the owner
creates it, with required reviewers, before the first production-level run.

## Load data

Players are named `load-<run-id>-p<seat>`; in CI the run id is `gh-<run_id>`. The ids of the games a
run creates are in `load-games.txt`, and `tests/HotDice.LoadTests/cleanup.sql` deletes exactly those
games' streams, snapshots and history rows. On a shared environment, run the cleanup after the test
so load games do not stay in `GameSummary` history or the usage queries. Usage KQL can exclude load
games by the `load-` name prefix. On an environment built for the test, tear it down instead
(`infra-teardown.yml`).

## Proposed SLOs

**These are proposals (#423).** They are not agreed. The runner reports each one with a verdict and
never fails a run on it. They become a gate only once a baseline on a production-sized environment
has confirmed or revised them, and that change is recorded here.

| Metric | Measured by | Proposed threshold at target load |
|---|---|---|
| Command p95 / p99 (POST `/api/games/**`) | Runner (slowest command step) + `performance-01-request-duration-percentiles.kql` | p95 < 300 ms, p99 < 800 ms |
| `GET /api/games/{id}` p95 | Runner + `performance-04-get-game-read.kql` | < 150 ms |
| Broadcast transit p95 | Runner (`BroadcastClock`, slowest message type) + `performance-08-broadcast-transit-latency.kql` | < 500 ms |
| Command → other screens | `performance-05-command-to-other-screens.kql` (real browsers only) | p95 < 1 s |
| 5xx error rate | Runner + `diagnostics-02-server-failures.kql`, `diagnostics-03-exceptions.kql` | < 0.1 % (S1); retries-exhausted 500s = 0 outside S5 |
| Postgres latency, CPU, credits, connections | `performance-03-postgres-latency.kql` + Azure metrics | Record; alert on credit exhaustion |
| Outbox / handler lag | `performance-07-wolverine-messaging.kql` | p95 < 250 ms |
| Reconnects / drops | `diagnostics-05-realtime-connection-health.kql`, `diagnostics-08-missed-broadcast-recoveries.kql` | 0 in S1/S4 |
| App memory / CPU | Container Apps metrics | S4: no steady memory growth over 2 h |

Only the first five come from the runner. The rest are read from App Insights and Azure metrics for
the run's time window.

## Reading a run

- **Steps table.** One row per endpoint. `Failed` counts anything that is not the expected answer;
  `5xx` counts server errors only. Requests cut off when the duration ends show as status `-100`
  ("operation timeout") in NBomber's report. A handful of these at the end of a run is normal.
- **Transit table.** `Received` is every broadcast a virtual player got; `Measured` is those with a
  synced clock. Transit is from the server's send (`sentAtMs`) to the client's receive, corrected for
  clock skew.
- **What broke first.** Correlate the minute a threshold tripped (NBomber's timeline) with Postgres
  CPU, credits and connections, the app's CPU and memory, and outbox lag for the same window.

## First local findings (not capacity numbers)

From short smoke runs while building the runner: the app and Postgres 16 on a 4-core container,
`Dice:Scripted=true`, warning-level logs.

- **S5, 10 writers, no think time, 40 s.** Six hot games, all consistent. 3 of about 24 000 requests
  ended in a 500: #310's three retries were exhausted on a contended stream, which is the failure the
  issue predicted. Most rejections were `PlayedOutOfTurn`.
- **Marten logs every optimistic-concurrency conflict at Error, with the SQL and a stack trace,
  before the #310 middleware retries.** The S5 run logged about 26 000 such entries in 40 seconds. In
  Azure each becomes App Insights ingestion. That is a candidate follow-up: lower that log category,
  or filter it, when the retry succeeds.

## Follow-ups

- The baseline on a production-sized environment (dev from `infra/env/dev.bicepparam`): the maximum
  sustained games and players, the first bottleneck with evidence, the S5 retry-exhaustion point and
  S4 trends. Then confirm or revise the SLOs here.
- Marten logs every optimistic-concurrency conflict at Error, with the SQL and a stack trace, before
  the #310 retry handles it. In Azure each one is App Insights ingestion. Lower or filter that log
  category when the retry succeeds.
- The #310 retry budget (3 retries at 50/100/250 ms) against contention: S5 with 10 writers on one
  game exhausted it 3 times in about 24 000 requests, giving 500s. Measure the exhaustion rate per
  writer count on the baseline and decide whether the budget or the client's double-tap guard should
  change.
- A weekly S1 + S5 schedule against dev, then a regression gate against a committed baseline.
- Optionally, a few real Playwright browsers during S1/S2 so `performance-05`/`-08` show real-user
  numbers under load.
- Issues for whatever bottleneck the baseline finds (for example Npgsql pool sizing, the Postgres SKU,
  a SignalR backplane with more replicas, the per-broadcast state read in `GameNotifier`).
