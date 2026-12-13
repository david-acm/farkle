# HotDice.LoadTests

Load and stress tests for HotDice (#423), written with [NBomber](https://nbomber.com). Each virtual
game drives the real HTTP API through the generated Kiota client and connects every player to
`/hubs/game`, the way the app does. Broadcast transit is measured on the client with
`BroadcastClock`, the same algorithm as the production SLI (#242).

This is a console runner, not a test project, so `dotnet test HotDice.sln` never runs it. Its pure
parts (the production guard, option parsing, scenario plans, percentiles, transit and consistency
checks, and the summary) are unit-tested in `tests/HotDice.LoadTests.Tests`, which CI runs.

The scenarios, the proposed SLOs and how to read a run are in
[`docs/load-testing.md`](../../docs/load-testing.md).

> **Licence.** NBomber is used under its free personal-use licence. No licence key is needed, and it
> logs "THIS VERSION IS FREE ONLY FOR PERSONAL USE" at start-up; leave that notice in place. Use by or
> for an organisation needs a paid Commercial Subscription (`WithLicense(key)`).

## Quickstart: a local run with docker-compose

Local numbers are useful to catch regressions. They are **not** capacity numbers: your machine is not
one 0.5 vCPU replica with a B1ms Postgres.

```bash
# 1. Postgres (the compose file reads POSTGRES_PASSWORD).
export POSTGRES_PASSWORD=farkle_dev_password
docker compose up -d postgres

# 2. The app, with scripted dice so every roll has a scoring die (virtual players need one).
#    Warning-level logs keep the console from being the bottleneck.
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5157 \
  Dice__Scripted=true Serilog__MinimumLevel__Default=Warning Serilog__MinimumLevel__Override__Microsoft=Warning \
  dotnet run --project src/WebApp --no-launch-profile

# 3. A short S1: 5 games of 2–4 players for 3 minutes.
dotnet run --project tests/HotDice.LoadTests -c Release -- \
  --target http://localhost:5157 --scenario s1 --games 5 --duration 3m
```

The run prints a Markdown summary and writes the report folder (`load-report/` by default):

| File | What it holds |
|---|---|
| `summary.md` | The proposed SLOs with a verdict, every step's latency, broadcast transit per message type, and the S5 consistency check |
| `nbomber_report_*.html` / `.csv` / `.md` | NBomber's own reports, with the per-interval timeline (S2 capacity is read off it) |
| `transit.csv` | Broadcast transit per message type |
| `load-games.txt` | The ids of every game the run created, for cleanup |

Exit codes: `0` the run finished (the SLOs are reported, never enforced), `2` bad options, `3` the
guard refused the target, `4` `/health/ready` did not answer 2xx.

The guard fails closed: `localhost` and loopback addresses are allowed; any other host must be
named in `--allowed-hosts`; the live app is production and needs `--allow-production true`. See
[`docs/load-testing.md`](../../docs/load-testing.md#safety-guard).

## Options

| Option | Default | Meaning |
|---|---|---|
| `--target` (or `LOAD_TARGET_URL`) | required | The app's base URL |
| `--scenario` | `s1` | `s1` steady · `s2` ramp to break · `s3` spike · `s4` soak · `s5` hot stream · `s6` read mix |
| `--games` | `5` | Concurrent games (S1, S4, S6; the S3 baseline) |
| `--players` | `2-4` | Players per game: a count or a range within 2–4 |
| `--duration` | per scenario | `ms`, `s`, `m` or `h`. S1/S6 15m, S2/S3 2m (the hold), S4 2h, S5 2m |
| `--think` | `1-3` | Seconds between two actions of a player; `0` for none |
| `--turns` | `3` | Turns each player plays before the players abandon the game |
| `--warm-up` | `30s` (`0` for S2, S3) | Unmeasured warm-up at the first phase's load |
| `--ramp-step`, `--max-games` | `2`, `50` | S2: games added every minute, and the ceiling to hold at |
| `--spike-factor` | `10` | S3: the spike is this many times `--games` |
| `--writers` | `20` | S5: concurrent writers on the hot game |
| `--readers` | `--games` | S6: concurrent history readers |
| `--allowed-hosts` (or `LOAD_ALLOWED_HOSTS`) | none | Remote hosts allow-listed for load, comma-separated. Any other non-loopback host is refused |
| `--allow-production` (or `LOAD_ALLOW_PRODUCTION`) | `false` | The only way to load production (the live app, a listed or `-prod` host) or an unlisted host |
| `--production-hosts` (or `LOAD_PRODUCTION_HOSTS`) | none | Extra hosts that count as production, comma-separated |
| `--report-dir`, `--run-id` | `load-report`, a UTC timestamp | Where the report goes; the tag in player names |

## Load data: tagging and cleanup

Every player a run creates is named `load-<run-id>-p<seat>`, so load games can be told apart in
the game history and in telemetry. Every game id is written to `load-games.txt`. To remove them:

```bash
psql "$LOAD_PG" -v ids="$(paste -sd, load-report/load-games.txt)" -f tests/HotDice.LoadTests/cleanup.sql
```

That deletes those games' event streams, `GameState` snapshots and `GameSummary` history rows, and
nothing else. On an environment built for the test, tearing the environment down is simpler.
