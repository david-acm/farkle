# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Repository Overview

**HotDice** is a sample .NET application demonstrating Event Sourcing, CQRS, and **vertical-slice
architecture** on the **Critter Stack** (Marten + Wolverine). It implements the Greedy/Farkle dice
game as a backend API + a frontend (Blazor Server host + WASM client) with **real-time multiplayer**
over SignalR.

The codebase prioritizes architectural patterns and test-driven development:
- **Event Sourcing** with **Marten** on a single PostgreSQL (events + the `GameState` snapshot)
- **CQRS** — commands mutate one event stream; a Marten `Inline` snapshot is the read model
- **Vertical slices** — one feature = one folder (command + pure decider + Wolverine.HTTP endpoint + response + tests)
- **Real-time multiplayer** — a cascaded notification through the Marten/Wolverine **outbox** → SignalR
- **Comprehensive testing** (domain unit, Alba + TrackedSession integration, bUnit component, Playwright E2E)

> **New here? Read [`docs/critter-stack-onboarding.md`](docs/critter-stack-onboarding.md) first** — slice
> anatomy, the Critter Stack mindset, dev heuristics, and an "add a slice" walkthrough. This file is the
> reference; that doc is the tour.

> **Mobile (HotDice, epic #334):** the stack decision is [ADR 0008](docs/decisions/0008-mobile-via-maui-blazor-hybrid.md)
> (MAUI Blazor Hybrid over a shared RCL; plan in [`docs/mobile-strategy.md`](docs/mobile-strategy.md)); the
> crosscutting practices ported from the reference mobile app — CI/CD, test tiers, device evidence loop, store
> runbooks, tooling — are inventoried in [`docs/mobile-practices-inventory.md`](docs/mobile-practices-inventory.md)
> with the translation decisions in [ADR 0009](docs/decisions/0009-mobile-practice-port-for-hotdice.md).
> The testable boundary — `src/HotDice.Client` (shared, UI-framework-free, desktop-tested) vs. the thin
> `src/HotDice.Shell` MAUI host — is [ADR 0010](docs/decisions/0010-mobile-testability-architecture.md).
> **The game UI lives in `src/HotDice.Ui`** (a Razor Class Library, namespaces `HotDice.Ui.*`) and is
> shared by the WASM site and the MAUI shell; `WebApp.Client` is now only the WASM entry point and
> contributes no types — architecture rules therefore guard `HotDice.Ui`, not it.
> **Store publishing (#341):** console-side work is runbooks, not tribal knowledge — start at
> [`docs/store-readiness.md`](docs/store-readiness.md) (order, secret names, owner sign-off record; all
> docs are indexed in [`docs/README.md`](docs/README.md)). Listing text and the asset manifest are
> versioned in [`assets/`](assets/README.md) and checked by `bash tests/scripts/store-assets.test.sh`.
> The data-safety / rating / privacy answers are **legal declarations**: drafts live in the runbooks,
> only the owner submits them, and a change to what the app sends off-device must update the data
> inventory in [`docs/privacy-policy-and-support.md`](docs/privacy-policy-and-support.md) first.
> **The shell is deliberately not in `HotDice.sln`** (a solution-wide build on a runner without the MAUI
> workloads would fail); it has its own `CI - Mobile Shell` workflow.

### Key Technologies

| Layer | Stack |
|-------|-------|
| Backend API | .NET 10, **Wolverine.HTTP 6.28** (endpoints + message bus + Marten-backed outbox) |
| Event store + read model | **Marten 9.23** on **PostgreSQL** (one store: events + the `GameState` snapshot) |
| Identity DB | PostgreSQL + EF Core (ASP.NET Identity) — the only EF-managed schema |
| Real-time | ASP.NET Core SignalR (`/hubs/game`) |
| OpenAPI | Built-in `Microsoft.AspNetCore.OpenApi` (`/openapi/v1.json`) |
| Frontend | Blazor Server host + Blazor WASM client, MudBlazor, BlazorState |
| API Client | Kiota-generated `HotDice.ApiClient` (shared by WASM client and tests) |
| Auth | JWT bearer (ASP.NET `AddJwtBearer`), ASP.NET Identity |
| Tooling | **JasperFx CLI** (`describe`/`resources`/`codegen`/`projections`), static prod codegen |
| Testing | xUnit, FluentAssertions, **Alba**, Playwright, Testcontainers, bUnit, Moq, AutoFixture |
| Infrastructure | Docker Compose, GitHub Actions CI/CD, CodeQL |

> **.NET version note:** `Directory.Build.props` sets a default `TargetFramework` of `net8.0`, but every project explicitly overrides it to `net10.0`. The repo targets **.NET 10** (`global.json` pins SDK `10.0.0`, roll-forward `feature`). The `verify-generated` CI job installs both 8.0.x and 10.0.x SDKs because the Kiota tooling needs 8.0.

---

## Project Structure

```
src/
├── HotDice/                      # Core: shared aggregate kernel + vertical slices (framework-embracing)
│   ├── Features/                  # ONE FOLDER PER SLICE — command handled by the endpoint, pure decider
│   │   ├── StartGame/  JoinPlayer/  BeginGame/  RollDice/  KeepDice/
│   │   ├── SetDiceAside/  ReturnDice/  PassTurn/  AbandonGame/  GetGame/  GetGameHistory/  Feedback/
│   │   │                          #   each: <Command>Decider.cs (pure) + <Command>Endpoint.cs (Wolverine.HTTP)
│   │   ├── Responses/             # GameState→DTO mappers (GameStateMapper/LobbyMapper/PassTurnMapper/AbandonGameMapper)
│   │   └── GameNotifications.cs   # cascaded outbox notifications (LobbyChanged, GameBegan, …, TurnChanged, PlayerAbandoned)
│   ├── Domain/GameAggregate/      # SHARED KERNEL: GameState (Marten snapshot), GameEvents (V1/V2),
│   │                              #   GameValidator, value objects (DieValue, Dice, PlayerId, …), IRandom
│   ├── Application/               # GameCreator, GameNotifier (pushes via IHubContext), GameBroadcastHandler, GameTelemetry (log shape only), feedback
│   ├── Realtime/                  # GameHub — the SignalR hub lives in the core; GameNotifier broadcasts to it directly (ADR 0005)
│   ├── CritterStackServiceExtensions.cs   # AddHotDiceCritterStack (AddMarten + IntegrateWithWolverine + AddWolverine)
│   └── HotDiceModuleServiceExtensions.cs   # domain/application DI (IGameCreator, IRandom, GameNotifier, …)
├── HotDice.Shared/                 # Merged dependency-free leaf shared with the WASM client (ADR 0006):
│   │                              #   Contracts/ (HTTP + SignalR DTOs) + Turns/ (TurnActionPolicy, GameStage) + Scoring/ (ScoreCalculator)
├── HotDice.Infrastructure/         # Auth/Identity infrastructure only (realtime moved to the core in #323)
│   ├── Identity/                  # AppUser, AppDbContext, Entra data source (AddHotDiceIdentity)
│   └── Migrations/                # EF Core Identity migrations (PostgreSQL)
├── HotDice.ApiClient/              # GENERATED Kiota client (do not hand-edit) — shared client
├── WebApp/                        # Blazor Server host (composition root)
│   ├── Internal/Generated/        # GENERATED Wolverine handler/endpoint code (static prod codegen — do not hand-edit)
│   ├── Auth/                      # Register/login minimal-API endpoints + JWT
│   └── Program.cs                 # Composition root (Critter Stack + Wolverine.HTTP + WASM)
├── WebApp.Client/                 # Blazor WASM entry point only (Program.cs + swagger.json); contributes no types
├── HotDice.Ui/                     # Razor Class Library: the game UI shared by the WASM site and the MAUI shell
│   ├── Features/                  # BlazorState GameState + Actions/ (Redux-like reducers)
│   ├── Pages/Game/Components/     # Dice tray (tap-to-select), Scoreboard, buttons
│   └── Services/                  # IGameService, IGameHubService, GameService/GameHubService, share/feedback
├── HotDice.Client/                 # UI-framework-free client core: API-client factory, realtime lifecycle (ADR 0010)
├── HotDice.Shell/                  # MAUI Blazor Hybrid host (not in HotDice.sln; own CI workflow)
└── Blazor.Dice/                   # Reusable CSS-3D dice component (RCL) + RotationCalculator

infra/                             # Azure Bicep IaC (AVM) — main.bicep + modules + env/*.bicepparam
├── modules/workload.bicep         # Container Apps env, WebApp app, Postgres, Key Vault, ACR, budget
└── modules/telemetry-workbook.bicep  # Azure Monitor Workbook over the saved KQL in docs/telemetry/queries (#224)

tests/
├── HotDice.Tests/                  # Domain unit + pure decider tests (Features/<Command>/*DeciderShould)
├── HotDice.WebTests/               # Integration (Alba + TrackedSession, Postgres via Testcontainers) — Slices/ per feature
├── HotDice.E2eTests/               # Playwright two-player happy path (+ Storyboard capture)
├── HotDice.SpaTests/               # bUnit component + BlazorState handler tests
├── HotDice.Client.Tests/           # Client core (lifecycle, API-client factory) — fakes only
├── HotDice.DeviceTests/            # Appium device happy path (not in HotDice.sln)
├── HotDice.LoadTests/              # NBomber load/stress runner, S1–S6 (#423) — a console app, not run by `dotnet test`
├── HotDice.LoadTests.Tests/        # Unit tests for the load runner's guard, options, plans and measurements
├── Blazor.Dice.Tests/             # Dice component rendering tests
└── HotDice.ArchitectureTests/      # ArchUnitNET guardrails (decider purity, slices inward-only)
```

Two solution files exist: **`HotDice.sln`** (full solution — use this) and `src/WebApp.sln` (web-only subset).

---

## Architecture: Event Sourcing, CQRS & vertical slices

> Full detail — with real slice code — is in
> [`docs/critter-stack-onboarding.md`](docs/critter-stack-onboarding.md). This is the summary.

### The request pipeline (one slice)

1. **Endpoint** (`Features/<Command>/<Command>Endpoint.cs`) — a static `[WolverinePost(...)]` method.
   Wolverine loads the aggregate via `[WriteAggregate(FromMethod = nameof(StreamId))] GameState state`
   (`StreamId(int) => $"game-{id}"` maps the int game code to the Marten stream key).
2. **Decider** (`Features/<Command>/<Command>Decider.cs`) — a **pure** `Decide(command, state) → events`
   the endpoint calls directly (commands are *not* dispatched as messages — the endpoint is the handler).
3. **Events** — the endpoint returns a tuple `(Results<Ok<T>, ProblemHttpResult>, Events, GameNotifications.X?)`.
   Wolverine appends `Events` to the stream; the response is built with `GameState.Fold(state, events)`
   (in-memory, no re-read).
4. **Snapshot** (`GameState`) — a Marten **`Inline` self-aggregating snapshot** rebuilt by conventional
   `Create`/`Apply` methods; it *is* both the aggregate and the read model (read-your-own-writes, no daemon).
5. **Broadcast** — if the endpoint returns a `GameNotifications.*`, Wolverine publishes it through the
   Marten **outbox** post-commit → `GameBroadcastHandler` → `GameNotifier` → SignalR (see below).

**Key files:**
- `src/HotDice/Domain/GameAggregate/GameState.cs` — the snapshot: `Create`/`Apply` (Marten replay) **and** a separate pure static `Fold` (deciders/tests/endpoints), plus `Score`, `GameId`, `Player`.
- `src/HotDice/Domain/GameAggregate/GameEvents.cs` — versioned event records (`V1` & `V2`) **only**. Events stay in the shared kernel (they're folded by `GameState` and are the persisted contract) — unlike commands, they do **not** move into slices; an arch test (`DomainPurityShould.NotDependOnTheSlices`) enforces it.
- `IErrorEvent.cs` / `DieValue.cs` / `Dice.cs` / `IRandom.cs` — the marker, the SmartEnum, the dice value object and the RNG seam, each in its own file alongside the events.
- `src/HotDice/Domain/GameAggregate/GameValidator.cs` — validator primitives (`PlayerIsInTurn`, `SingleRoll`, `PlayerCanPass`, …).
- `src/HotDice/Features/<Command>/<Command>Command.cs` — the slice's command record (each slice owns its own).
- `src/HotDice/Domain/GameAggregate/PlayerId.cs` — the player-id value object (shared by the events, `GameState` and every command).
- `src/HotDice/CritterStackServiceExtensions.cs` — `AddHotDiceCritterStack` (Marten + Wolverine wiring).

### Validation-as-events

Invalid operations do **not** throw. The decider returns an event implementing **`IErrorEvent`**
(`PlayedOutOfTurn`, `RolledTwice`, `PassedWithoutRolling`, `DieNotAvailableToSetAside`, …). The
endpoint inspects the produced events, maps the **first** `IErrorEvent` to a **400 `ProblemDetails`**
(`TypedResults.Problem(statusCode: 400, title: error.GetType().Name)`), and returns an **empty
`new Events()`** so nothing is appended. Error events have **no `Apply` overload** — they're recorded
as facts but inert on replay. No rule is duplicated in HTTP middleware or the client.

### Event versioning

`V1` and `V2` events coexist. `V2` adds fields (e.g. `PlayerJoined` +Color, `DiceRolled`/`DiceKept`
+`GameStage`). `GameState` has `Apply`/`Fold` handlers for **both**. **Never modify a stored `V1`
schema — add a new `V2` record.**

### Real-time multiplayer (SignalR via the outbox)

```
Features/GameNotifications.cs            # LobbyChanged, GameBegan, DiceRolled, TableChanged, TurnChanged, PlayerAbandoned
  → Application/GameBroadcastHandler.cs  # Wolverine Handle(...) per notification (runs after commit)
  → Application/GameNotifier.cs          # reloads the fresh GameState via IQuerySession, then pushes it
  → IHubContext<GameHub> → SignalR group "game-{id}"   # GameHub is in HotDice/Realtime/ (core); no port (ADR 0005)
```

A slice broadcasts by **returning** a `GameNotifications.*` from its endpoint — never by calling the hub
directly. Because it rides the Marten outbox, a broadcast only fires for events that actually committed.
The client (`GameHubService`) listens and dispatches a BlazorState action so other players' UIs update live.

**Versioned snapshots (#422).** Every game payload — each broadcast, each command response and
`GET /api/games/{id}` — carries `Version`, the game stream's version it was built from (`GameState.Version`;
command responses get the post-append version from `SliceOutcome`). The client store applies a snapshot only
if it is newer than `AppliedVersion` (`GameState.ShouldApply`, one guard for every source), so arrival order
doesn't matter; `0` means unknown (an older server) and applies as before. The in-turn player's dice,
tap-selection and turn score are local and never discarded by the guard. Restores run one at a time
(`HotDice.Client.Realtime.SerialSnapshotReads`): a trigger during a read shares one follow-up read.

---

## Domain Model Concepts

### Commands (one per slice)
`StartGameCommand`, `JoinPlayerCommand`, `BeginGameCommand`, `RollDiceCommand`, `KeepDiceCommand`,
`SetDiceAsideCommand`, `ReturnDiceCommand`, `PassTurnCommand`, `AbandonGameCommand`. Each lives **in its own slice**
(`Features/<Command>/<Command>Command.cs`) next to the decider and endpoint that use it — a command is
one slice's write-side input, not shared kernel. Value objects the commands are built from (`GameId`,
`PlayerId`, `DieValue`) stay in `Domain/GameAggregate/`.

### Game stages (`src/HotDice.Shared/Turns/GameStage.cs`)
```csharp
public enum GameStage { None, Rolling, Keeping, Finished, WaitingForPlayers }
```
Persisted **by ordinal** (it's stored on `V2` events / the snapshot as `(int)`), so **only append new
members at the end — never reorder or renumber.**

### Game flow
1. `StartGame` → `GameStarted` (a fresh `game-{id}` stream via `IGameCreator` with id-collision retry)
2. `JoinPlayer` (one per player; ids assigned sequentially) → `BeginGame` once enough players joined
3. `RollDice` → dice appear in the table center (stage → Keeping)
4. `SetDiceAside` / `ReturnDice` → move scoring dice between zones (local selection)
5. `KeepDice` → lock the set-aside dice into the hand, update the turn score
6. `PassTurn` → bank the score, rotate to the next player. Reaching the winning score (`WinningScore`) → `GameWon` (stage → Finished)
7. `AbandonGame` (any seated player, only while the game is in play — #392) → `PlayerAbandoned`: the player leaves the rotation and the scoreboard (they stay on record in `GameState.AbandonedPlayers`, and their banked points stay in `ScoreTable`). If it was their turn, the unfinished turn is discarded and the next player starts a fresh one. In a two-player game the decider follows it with `GameWon` for the opponent; a solo player leaving closes the game with no winner. Rejected in the lobby and after the game is finished (`GameNotInPlay`) and for anyone not seated (`PlayerNotInGame`)

### Scoring
Scoring lives in the pure **`src/HotDice.Shared/Scoring/ScoreCalculator.cs`** (shared by the server
decider *and* the WASM client's live turn-score preview — one source of truth, no duplicated rules).
Tricks include a straight, three-of-a-kind (face × 100), ones/fives, and a full run; the exact
pattern semantics + any combo multipliers live in `ScoreCalculator.cs`. `TurnActionPolicy`
(same project) is the single source of truth for which action (`CanRoll`/`CanKeep`/`CanPass`) is legal
at the current stage — consulted by both `GameValidator` and the client's button gating.

### Key value types (`Domain/GameAggregate/`, one file each)
- **DieValue** (Ardalis SmartEnum, `DieValue.cs`): One…Six (Unicode pip glyphs ⚀⚁⚂⚃⚄⚅), plus `None`
- **PlayerId** (record, `PlayerId.cs`): int wrapper with implicit conversions
- **Player** (record): `(int Id, string Name, string Color)`
- **GameId** (record): int wrapper, `None = new(0)` sentinel
- **Score** (record): int wrapper with implicit conversions
- **GameState** (public record): the Marten snapshot — `Id` (`"game-{code}"`), `Code`, `GameStage`, `Winner`, `TurnScore`, `HasActedThisTurn`, `Players`, `TableCenter`, `DiceKept`, `DiceSetAside`, `TurnNumber`, `ScoreTable`

---

## HTTP API

All game/feedback endpoints are **Wolverine.HTTP** static methods (`Features/<Command>/<Command>Endpoint.cs`),
hosted via `app.MapWolverineEndpoints(...)`. Mutating endpoints take
`[WriteAggregate(FromMethod = nameof(StreamId))] GameState state` and return a tuple
`(Results<Ok<TResponse>, ProblemHttpResult>, Events, GameNotifications.X?)`.

| Endpoint | Route (POST unless noted) | Response |
|----------|---------------------------|----------|
| StartGame | `/api/games` | `StartGameResponse(Id)` |
| JoinPlayer | `/api/games/{gameId}/players` | `JoinPlayerResponse` → `LobbyChanged` |
| BeginGame | `/api/games/{gameId}/start` | → `GameBegan` |
| RollDice | `/api/games/{gameId}/players/{playerId}/rolls` | `RollDiceResponse` → `DiceRolled` |
| SetDiceAside | `/api/games/{gameId}/players/{playerId}/setasides` | `SetAsideResponse` → `TableChanged` |
| ReturnDice | `/api/games/{gameId}/players/{playerId}/putbacks` | → `TableChanged` |
| KeepDice | `/api/games/{gameId}/players/{playerId}/keeps` | `KeepDiceResponse` → `TableChanged` |
| PassTurn | `/api/games/{gameId}/players/{playerId}/turns` | `PassTurnResponse` → `TurnChanged` |
| AbandonGame | `/api/games/{gameId}/players/{playerId}/abandon` | `PlayerAbandonedResponse` → `PlayerAbandoned` |
| GetGame | `GET /api/games/{gameId}` | `GameStateResponse` (reads the snapshot; no decider) |
| GetGameHistory | `GET /api/games/history?page=&pageSize=&player=` | `GameHistoryResponse` (paginated finished games from the `GameSummary` projection; no decider) |
| Feedback | `/api/feedback` | `SubmitFeedbackResponse` (append-only; no decider) |

`PassTurnResponse` carries the full scoreboard (`PlayerScore[]`) + optional winner. All DTOs live in
`src/HotDice.Shared/Contracts/HttpRequests.cs` / `HttpResponses.cs`.

**Auth endpoints** (`src/WebApp/Auth/`, **minimal APIs**, anonymous — Identity's `UserManager` isn't
Wolverine-codegen-resolvable, so they're not slices):
- `POST /api/auth/register` — creates an Identity user
- `POST /api/auth/login` — verifies credentials, returns a JWT (`Auth:JwtSecret`, HMAC-SHA256)

Auth is **off by default**; game endpoints are anonymous unless `Auth:RequireAuthorization` is `true`
(then `Program.cs` calls `opts.RequireAuthorizeOnAll()`).

---

## Frontend (Blazor WASM Client)

### State Management (BlazorState)

The game UI (`HotDice.Ui`, in the WASM site and the MAUI shell) uses **BlazorState** (a Redux/MediatR-like pattern). `GameState` (`src/HotDice.Ui/Features/GameState.cs`) holds game/player IDs, turn score, `CurrentPlayerId` (+ `IsMyTurn`), the live `Scoreboard`, `WinnerName` (+ `IsGameOver`), dice in play, and error/modal UI flags. Mutations happen through **Actions** (each is a nested `Action` record + `Handler`):

| Action | Purpose |
|--------|---------|
| `CreateGame` | Calls the API to start a game, stores the game id |
| `SetGameId` | Stores the game id from the route |
| `JoinPlayer` | Joins the current game, seeds player id/name + scoreboard |
| `BeginGame` | The host begins the game from the lobby (API call) |
| `RollDiceAction` | Rolls dice; on failure sets error state |
| `SetDiceAside` | A tap toggles a die between rolled and set-aside (selected) in the tray, and tells the API (`setasides` / `putbacks`) so spectators see the selection |
| `ConsumeRollAnimation` | Clears the one-shot roll-animation flag once a die has finished spinning |
| `KeepDice` | Sends set-aside dice to the API, updates turn score |
| `PassTurn` | Passes the turn locally (API call), updates scoreboard/winner |
| `RemotePlayerJoined` / `RemoteGameBegan` | Apply lobby broadcasts received via SignalR |
| `RemoteTableChanged` | Applies a live table snapshot (roll / set-aside / keep) received via SignalR |
| `RemoteTurnChanged` | Applies a turn change received via SignalR `OnTurnChanged` |
| `RestoreGameState` | Rebuilds the view from `GET /api/games/{id}` after a refresh or reconnect (one read at a time; applied only if newer than the view, #422) |
| `LeaveGame` | Resets game state |
| `AbandonGame` | Tells the API the player abandons the game, then resets game state (a failed call leaves the store as it was — BlazorState rolls back and does not rethrow) |
| `RemotePlayerAbandoned` | Applies a departure received via SignalR `OnPlayerAbandoned` (scoreboard, turn, winner) |
| `ToggleErrorModal` | Shows/hides the error modal |

Registered via `services.AddBlazorState(...)` in `ClientServiceExtensions.RegisterClientServices`.

### Services (`src/HotDice.Ui/Services/`)
- **`IGameService` / `GameService`** — adapter over the Kiota `HotDiceApiClient`; one method per game command. Returns Ardalis `Result<>` where a call can fail. *(This is the **client** service — unrelated to the removed server-side Eventuous `GameService`.)*
- **`IGameHubService` / `GameHubService`** — SignalR client connection (connect/disconnect, `OnTurnChanged`).
- **`IRotationCalculator` / `RotationCalculator`** (in `src/Blazor.Dice/`) — maps a `DieValue` to CSS 3D rotation angles `(x, y, z)` for rendering a die face (optional random spin). Registered as a singleton.

### Components (`src/HotDice.Ui/Pages/Game/Components/`)
`Game.razor` (route `/games/{gameId:int}`) composes: **Scoreboard** (compact MudSimpleTable, leader highlight, winner banner), **GameDiceTray** — a thin state binding over the reusable **`Blazor.Dice.DiceTray`** (a *tap-to-select* grid: tapping a die toggles it between rolled and set-aside; the library owns the selected visual), each die a **Die** (CSS 3D die using `IRotationCalculator`), **SelectionScore** (live score of the current set-aside selection), **TurnStatus**, **RollDiceButton**, **KeepButton**, **PassTurnButton**, **AbandonGameButton** (inline two-step confirmation, #392), **TurnScore**, **GameTitle**, and the reusable **AppButton**. `Features/Actions/Components/ErrorModal.razor` renders domain errors.

### Game-screen UI conventions & gotchas

These were established/learned while polishing the in-game screen (issue #97) and are easy to break. **Verify any UI change with the storyboard capture at all three viewports** (see Testing Patterns).

- **No-scroll constraint (hard requirement).** Every game screen must fit entirely within the viewport — no vertical or horizontal scroll — at *every* stage (landing, lobby, before/after roll, set-aside, keep, pass, win) and at all three supported sizes: **mobile 390×844, medium 1280×800, large 1920×1080**. `Game.razor` lays the in-play view out as a single flex column (`Game.razor.css`).
- **MudBlazor + component-scoped CSS needs `::deep`.** Blazor scoped `.razor.css` only decorates elements the component renders *directly* — it does **not** reach into child components, so a bare `.mud-button-root` rule silently does nothing against `MudGrid` / `MudButton`. Wrap the MudBlazor markup in a plain element you own (e.g. `<div class="dice-area">`) and target descendants with `::deep` (`.dice-area ::deep .mud-button-root { … }`). Prefer scoped classes / MudBlazor props over inline styles.
- **Dice rendering.** `Die` sizes itself from a `--die-size` custom property; override it on a wrapper (closer than the Die's own `:root`) to resize per breakpoint, and reserve a slot wider than the box (the tilted 3D die overshoots it). On mobile the dice are smaller, laid out **two rows of three** (set the ⅓ width on the `.dice-tray-die` wrapper, not the inner slot), and the `.die.solid` depth body is hidden (it shows as a grey slab at small sizes). Pip margins must scale with `--die-size` (not `vh`) or they overflow the face.
- **Tap-to-select dice tray (#196).** The in-play dice are a single grid (`Blazor.Dice.DiceTray`); tapping a die toggles its `.selected` state (a scale transform + selected face), which replaced the old drag-and-drop "Rolled"/"SetAside" drop zones. The tray is presentational and owns the selected visual; `GameDiceTray` maps a tap to the `SetDiceAside` BlazorState action, and `SelectionScore` shows the live score of the current selection. Binding is guarded by `tests/HotDice.SpaTests/Components/DiceTray/BindingShould.razor`. (On touch this is already native — no HTML5 drag-and-drop, which matters for a future MAUI/mobile port; see [`docs/mobile-strategy.md`](docs/mobile-strategy.md).)
- **Feedback icon lives top-right (#277).** The global `FeedbackWidget` (in `MainLayout`, so on every screen) floats over the empty right end of the app bar — *not* bottom-right, where it sat on top of **Pass Turn**. The storyboard asserts at every in-game frame that it covers no turn action and adds no scroll. Rage-click detection is Blazor-native (`RageClickBoundary` → the pure, `TimeProvider`-driven `RageClickDetector`): no script helper, so it behaves the same in the mobile WebView.
- **Button labels are load-bearing.** The E2E and storyboard tests click by visible text (`button:has-text('Roll' | 'Keep' | 'Pass Turn')`); *set-aside is a tap on a die, not a button*. **Do not rename** these labels — restyle instead (e.g. equalize heights by stretching each button to fill its grid cell; shrink the mobile font to control wrapping).
- **Contrast.** Yellow is the primary colour; set `PrimaryContrastText` (dark) in the theme so text/icons on filled yellow buttons stay legible. Yellow used as *text* on dark backgrounds (titles, scores, game code) is unaffected.

---

## Development Commands

### .NET SDK on Claude Code web / remote sessions
Remote web/cloud containers are ephemeral and ship **without the .NET SDK** — `dotnet` isn't on `PATH`, and the usual `dotnet-install.sh`/CDN hosts are blocked by the network allowlist, so build/test/Kiota all fail until you install it. Install both SDKs via apt from the allowlisted `packages.microsoft.com` (10.0 to build/run, 8.0 for Kiota). Playwright's browser CDN is blocked too — use Microsoft Edge via `PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH`. **Full runbook (commands, rationale, the SessionStart-hook option, Chromium): [`docs/remote-sessions.md`](docs/remote-sessions.md).** Local dev machines and CI are unaffected.

### Build & Restore
```bash
dotnet restore HotDice.sln
dotnet build HotDice.sln
dotnet build HotDice.sln -c Release
```

### Run Tests

**All tests:** `dotnet test HotDice.sln`

**Single test by name:**
```bash
dotnet test --filter "FullyQualifiedName~GameHappyPath"
dotnet test tests/HotDice.Tests/HotDice.Tests.csproj --filter "FullyQualifiedName~PassTurnDecider"
```

**By category:**
- Domain unit + deciders: `dotnet test tests/HotDice.Tests/HotDice.Tests.csproj`
- Integration (Alba + TrackedSession, needs Postgres): `dotnet test tests/HotDice.WebTests/HotDice.WebTests.csproj`
- Component (bUnit WASM): `dotnet test tests/HotDice.SpaTests/HotDice.SpaTests.csproj`
- E2E (Playwright): `dotnet test tests/HotDice.E2eTests/HotDice.E2eTests.csproj --filter "FullyQualifiedName~GameHappyPath"`
- Client core, the **fast mobile tier** (device-free, < 1 s): `dotnet test tests/HotDice.Client.Tests/HotDice.Client.Tests.csproj`
- Device, the **slow mobile tier** (needs a booted emulator/simulator; deliberately **not** in `HotDice.sln`, so `dotnet test HotDice.sln` never reaches it — no filter needed): `UITEST_PLATFORM=android bash tests/scripts/device-happy-path.sh`
- Load and stress (#423), a console runner kept out of `dotnet test`: `dotnet run --project tests/HotDice.LoadTests -c Release -- --target http://localhost:5157 --scenario s1` against an app started with `Dice__Scripted=true`. Its pure parts are tested in `tests/HotDice.LoadTests.Tests`. Scenarios, the **proposed** SLOs and the manual `Ops - Load Test` workflow (`load-test.yml`, never on a PR; fails closed: only loopback or a `LOAD_ALLOWED_HOSTS` host, and the live app only with `allow_production`): [`docs/load-testing.md`](docs/load-testing.md).
- Just what your uncommitted change can affect: `.claude/hooks/test-on-edit.sh --affected` lists those fast projects (the Stop hook below runs them).

**Run it locally against a local backend:** `tests/scripts/run-local.sh web|android|ios` boots Postgres and the WebApp, then for a mobile target deploys the shell to one pinned emulator/simulator with the backend URL baked in. Runbook: [`docs/mobile-local-loop.md`](docs/mobile-local-loop.md).

`HotDice.WebTests` boots the real host with **Alba**; provide Postgres via **`FARKLE_TEST_PG`** (a
connection string) or let it spin a **Testcontainers** `postgres:16-alpine`. There is **no EventStore** —
Postgres is the only dependency.

### JasperFx CLI (runs against the real configuration)
```bash
dotnet run --project src/WebApp -- describe            # resolved Marten/Wolverine config
dotnet run --project src/WebApp -- resources list      # endpoints, subscriptions, …
dotnet run --project src/WebApp -- codegen write       # (re)write static handler/endpoint code
dotnet run --project src/WebApp -- codegen test        # compile every handler/endpoint (CI + a WebTest use this)
dotnet run --project src/WebApp -- db-apply            # apply the Marten schema
dotnet run --project src/WebApp -- projections rebuild  # rebuild projections
```

### Run the Application Locally

**Prerequisites:** Docker & Docker Compose (just PostgreSQL now).
```bash
docker-compose up -d                              # PostgreSQL
dotnet run --project src/WebApp/WebApp.csproj     # Blazor Server host (serves the WASM client too)
# Browse to https://localhost:5001 (or http://localhost:5000)
```

**Default seeded user** (created on startup if missing): `player1@email.com` / `Pass@word1`.

**Configuration** (`appsettings.Development.json`): the Marten/Identity Postgres connection (localhost:5432),
and the backend URL the WASM client calls (`BackendUrl`). Marten auto-creates its schema on boot; there's
no EventStore connection string.

### Database Migrations (EF Core — **Identity only**)
Marten manages its own schema (`AutoCreate.CreateOrUpdate`). **Only ASP.NET Identity uses EF migrations:**
```bash
dotnet ef migrations add <Name> -p src/HotDice.Infrastructure/HotDice.Infrastructure.csproj -s src/WebApp/WebApp.csproj
dotnet ef database update  -p src/HotDice.Infrastructure/HotDice.Infrastructure.csproj -s src/WebApp/WebApp.csproj
```
Identity migrations are applied automatically on startup (outside the `NSwag` environment); the app re-seeds the default user.

### Linting & Code Quality
- **.editorconfig** — formatting rules
- **`TreatWarningsAsErrors = true`** (`Directory.Build.props`) — all warnings must be fixed
- **Nullable reference types enabled**
- **CodeQL** SAST runs in CI (`security-and-quality` query suite for C#); generated code is excluded via `.github/codeql/codeql-config.yml`
- **StyleCop.Analyzers** (#30) — pinned once in `Directory.Build.props` (`PrivateAssets=all`), so every
  project gets it, the MAUI shell and `HotDice.DeviceTests` included. Rules are tuned in the `StyleCop.Analyzers`
  section at the end of `.editorconfig`: each rule that fights an existing convention (`_camelCase` fields,
  no `this.`, usings outside a file-scoped namespace, aligned columns, tuple-returning endpoints, several
  types per file, no mandatory XML docs) is switched off with a one-line reason; everything else is on and,
  with `TreatWarningsAsErrors`, fails the build. `stylecop.json` sets the 2-space indentation the code
  fixes use. Generated code (`src/WebApp/Internal/Generated`, `src/HotDice.ApiClient`, `*.g.cs`) is marked
  `generated_code = true` and never analysed. Fix violations with
  `dotnet format HotDice.sln analyzers --diagnostics SAxxxx --severity warn`, but review its brace fixes
  in 4-space-indented files (it re-indents them at 2). To turn a rule off, add it to that section with
  its reason — don't sprinkle `#pragma` suppressions.

---

## Continuous Integration

### `.github/workflows/e2e-happy-path.yml` (name: **CI - Tests**) — runs on PRs to `main`
1. **`test` (Unit & Integration Tests)** — restores/builds `HotDice.sln`, runs unit → integration (pulls `postgres:16-alpine` for Testcontainers; **no EventStore**) → SPA component tests, coverage to Codecov + TRX artifacts.
2. **`verify-generated`** — regenerates the OpenAPI doc (`-p:GenerateSwagger=true`) and the Kiota client, then **fails if the committed generated files differ**. Installs .NET 8 + 10 + `wasm-tools`.
3. **`verify-codegen`** — regenerates the Wolverine static codegen (`codegen write` in the NSwag env — no DB/WASM) and **fails if `src/WebApp/Internal/Generated` drifts**.
4. **`e2e`** — installs Playwright Chromium, runs `GameHappyPath` (Alice + Bob), uploads videos/screenshots/logs/TRX, parses failures into job outputs.
5. **`deploy-pages`** (`needs: e2e`, `if: always()`) — publishes the E2E videos to GitHub Pages and **upserts** a PR comment (marker `<!-- e2e-video-report -->`) linking `runs/{run_id}/`. Runs `.github/scripts/generate-pages.sh`. **One-time setup:** an admin must enable Pages (branch `gh-pages` / `/`).

### `.github/workflows/storyboard.yml` (name: **CI - Storyboard**) — PRs to `main`
Runs in parallel with `CI - Tests`; runs the storyboard-tagged E2E tests (`--filter "Category=Storyboard"`), captures multi-viewport screenshots, and **upserts** a PR comment (marker `<!-- e2e-storyboard-report -->`) linking `runs/{run_id}/storyboard.html`.

`generate-pages.sh` is **dual-mode** (`MODE=videos` default | `screenshots`); both publishers write into the same `runs/{id}/` tree and share a `concurrency: gh-pages-publish` group.

> **`gh-pages` is kept to a single commit.** Each publisher re-roots the branch to one orphan commit and force-pushes, so the large `.webm`/screenshot blobs never accumulate in history. **Do not** switch these steps back to an incremental `git commit … && git push` — a prior incremental approach grew `.git` to ~4.6 GB of dead video blobs.

### `.github/workflows/codeql.yml` (name: **CI - CodeQL**)
Push/PR to `main` + weekly. Builds the solution and runs CodeQL C# analysis (generated code excluded via `.github/codeql/codeql-config.yml`).

### `.github/workflows/infra-validate.yml` (name: **CI - Infra Validate**) — PRs touching `infra/**`
Builds + lints the Bicep + PSRule, credential-free. This is the gate for infra changes (Bicep can't be linted in remote dev containers).

### Mobile shell (HotDice) — compile gate + signed device builds
- **`CI - Mobile Shell` (`mobile-shell.yml`)** — PR compile gate. Builds `HotDice.Shell` for the Android head on Linux (installs `maui-android`), **no signing, no device**. The shell is deliberately not in `HotDice.sln`, so it's built on its own here.
- **`CD - Mobile Device Builds` (`mobile-build.yml`, #338)** — on merge to `main`, produces signed store-ready **`.aab`** (Android/Linux) and **`.ipa`** (iOS/macOS) via the reusable `mobile-android-build.yml` / `mobile-ios-build.yml` (`workflow_call`) + the `setup-maui` composite action. Version is Play-safe monotonic from `.github/scripts/mobile-version.sh` (`version_code = github.run_number`, guarded against the 2.1e9 ceiling; tested by `tests/scripts/mobile-version.test.sh`). Signing material is base64 **repository secrets** decoded at build time (never in the repo) — encode/rotate runbook: [`docs/mobile-signing-secrets.md`](docs/mobile-signing-secrets.md). Until those secrets exist each job builds **unsigned** with a warning, so the gate is provable from day one. Store upload is `CD - Mobile Store Release` (below).
- **`CD - Mobile Store Release` (`mobile-release.yml`, #340)** — on a green `CD - Mobile Device Builds` run of `main` (or dispatched with a build run id), uploads the signed `.ipa` to **TestFlight** (`xcrun altool` + App Store Connect API key) and the `.aab` to the **Google Play internal track** (Android Publisher API via keyless Workload Identity Federation), each job behind its own **required-reviewer environment** (`testflight`, `google-play-internal`). With no store variables set, or an unsigned / debug-signed build, each store **skips with a notice** and uploads nothing. Logic in `.github/scripts/mobile-release-*.sh`, `play-upload.sh`, `testflight-upload.sh`, tested store-free by `tests/scripts/mobile-release.test.sh` (`CI - Mobile Scripts`). Runbook, configuration names and the owner's checklist: [`docs/mobile-store-release.md`](docs/mobile-store-release.md).
- **`CI - Mobile Device UI` (`mobile-device-uitest.yml`, #339)** — per-PR on-device UI happy path on **both platforms**. A fast device-free preflight (`HotDice.Client.Tests` + the gate's own script tests) gates two reusable jobs: `mobile-device-android.yml` (KVM-accelerated emulator via `reactivecircus/android-emulator-runner`, AVD snapshot cached) and `mobile-device-ios.yml` (a simulator on the `xcode-27` runner, Postgres from Homebrew, app built with `-p:HotDiceDeviceTest=true` so Appium can attach to the `WKWebView`). Each installs the built app, starts Appium and runs `HotDice.DeviceTests` via `tests/scripts/device-happy-path.sh`; the publisher upserts one PR comment (marker `<!-- device-uitest-report -->`, a row per platform) linking the Pages page with both recordings. **Non-blocking** (`blocking: false` → `continue-on-error`); the flip to required is setting `blocking: true` on both jobs, once both platforms have been green across a week of real PRs (#339). Driver decision: [ADR 0011](docs/decisions/0011-mobile-ui-test-driver.md); runbook: [`docs/mobile-device-testing.md`](docs/mobile-device-testing.md).
- **`CI - Mobile Device Nightly` (`mobile-device-nightly.yml`, #339)** — the breadth matrix, on a daily cron (and on a PR when the `run-device-nightly` label is applied): the same two reusable jobs across Android older/newest OS, tablet and low-end profiles and iOS oldest-installed-runtime, iPad and entry-level iPhone. Reports **separately** from the PR gate — its own run status and summary, never a PR comment — and here a failed cell fails the run.
- **iOS toolchain gotcha:** the .NET iOS SDK builds only with the Xcode whose major.minor matches its own, and both the floating workload and a runner image's default Xcode drift. iOS jobs therefore run on `xcode-27`, and `setup-maui` selects the Xcode the installed workload asks for (`.github/scripts/select-xcode.sh`). An app built with the iOS 27 SDK must also use the UIKit scene lifecycle (`Platforms/iOS/SceneDelegate.cs` + `UIApplicationSceneManifest`).

### `.github/workflows/tooling-scripts.yml` (name: **CI - Tooling Scripts**) — PRs touching `.claude/**` or the tooling scripts
Runs `tests/scripts/test-on-edit.test.sh` and `tests/scripts/run-local.test.sh` (stubbed `dotnet`/`adb`/`xcrun`, no SDK or device) on Linux **and** on macOS under the system bash 3.2, so the hook and the run loop stay portable to a Mac.

### Deployment (CD) — two paths
Deploys to Azure run on push to `main` (full runbook in [`infra/OPERATIONS.md`](../infra/OPERATIONS.md)). The line is *resource topology/config vs. just the running app version*:
- **`CD - App Release` (`app-release.yml`)** — the everyday path. A `src/**` change triggers **`CI - Image`** (`build-image.yml`), which builds/pushes `webapp:<sha>` + `:latest` to the persistent ACR, then chains App Release: a fast `az containerapp update` (no ARM, seconds). **Ungated** except `vars.DEPLOY_ENABLED == 'true'`, so its OIDC ids come from **repository** variables, not the gated `production` environment.
- **`CD - Infra Deploy (workload)` (`infra-deploy.yml`)** — full-stack ARM (`az deployment sub create`) for `infra/**` changes and the scheduled re-provision. Deploys the WebApp on `:latest`, so it also rolls the app. Stays **gated** on the `production` environment (required reviewer) and holds the real secrets.

Both share a `concurrency: workload-deploy` lock so they never run at once. Since `:<sha>` and `:latest` are pushed together and full deploys use `:latest`, the two never diverge. **Gotcha:** if a run in that shared lock is *cancelled while queued*, the group can wedge and stop dispatching — cancel the wedged run to clear it. **Budget gotcha:** the Azure consumption budget's `startDate` is pinned in `workload.bicep` (Azure forbids changing it on redeploy); keep it first-of-month.

**Post-deploy smokes (report-only, never roll back).** The roll's `post-deploy-e2e` (web, Playwright) and **`CD - Mobile Post-Deploy Smoke`** (`mobile-post-deploy.yml`, #345: the Android device happy path against the deployed URL, chained with `workflow_run` on `CI - Image`/`CD - App Release` so it stays out of the `workload-deploy` lock) share `.github/scripts/wait-ready.sh` (the `/health/ready` gate) and `appinsights-smoke-link.sh` (the telemetry window link). After an approved store upload, `mobile-release.yml` checks the channel: App Store Connect processing (`asc-build-check.sh`), the Play track (`play-track-check.sh`), and the happy path on the released `.aab` via bundletool. The steps a human takes on failure are in `docs/mobile-device-testing.md` and `docs/mobile-store-release.md`.

### Diagnosing E2E Failures
The `e2e` job uploads `e2e-trx-<run_id>` (TRX + stack traces), `e2e-logs-<run_id>`, `e2e-videos-<run_id>` (`.webm`), `e2e-screenshots-<run_id>` (PNGs). **Check the upserted PR comment first** (failing test names + messages + the inline-video Pages link) before downloading artifacts.

---

## Testing Patterns

### Testing Layers — what belongs where

Pick the layer that can answer the question with the least machinery. Overlap is fine **only** when each layer is asserting something the others can't.

| Layer | Project | Owns | Does **not** own | Heuristic |
|---|---|---|---|---|
| **Domain unit / decider** | `HotDice.Tests` | All business rules: deciders (`(command, state) → events`), scoring, state fold, validators. Pure, no I/O. | HTTP, DOM, DI wiring, SignalR. | *"If the test wouldn't change when we swap Wolverine.HTTP for ASP.NET MVC, it belongs here."* |
| **Handler unit (frontend)** | `HotDice.SpaTests/Handlers` | BlazorState `Handler` classes in isolation: mocked client `IGameService`, dispatch the action, assert `GameState` mutation. No bUnit, no DOM. | Business rules (the client is a thin shell). Component rendering. | *"Given a state and a mocked service response, what does the store look like after?"* |
| **Component (bUnit)** | `HotDice.SpaTests/Components` | Rendering, conditional UI (`Disabled`, visibility), event wiring, CSS-class invariants. Mocked `IGameService`/`IGameHubService`. | State-machine internals (handler's job). End-to-end flows (E2E's job). | *"Given this state, does the DOM look right and do clicks fire the right actions?"* |
| **Web integration** | `HotDice.WebTests` | HTTP contract (status/JSON shape), Wolverine.HTTP routing, Marten round-trip, **outbox broadcast** (TrackedSession), Identity/JWT. Real Postgres via Testcontainers. | Exhaustive business rules (in domain unit) — one happy + one representative error path per slice. Frontend rendering. | *"Does the wire format and the wiring still hold together?"* |
| **E2E** | `HotDice.E2eTests` | Real-browser flow: WASM hydration, two-player happy path, SignalR turn flip, CSS layout, win condition. Playwright + real backend + Postgres. | Edge-case business rules; every error path. | *"Can a real user, in a real browser, complete a meaningful journey?"* |
| **Client core (mobile + web)** | `HotDice.Client.Tests` | Rules shared by every client: the realtime **app-lifecycle** (background disconnect, foreground reconnect-then-resync, idempotent resume, retryable failure) and the **API-client factory** over a fake `HttpMessageHandler`. Fakes only — no device, emulator, WebView or server. | Anything needing a real WebView or a real socket (device tier). UI rendering (bUnit). | *"Would this break on a phone for a reason a browser never shows? Then it belongs here, not on a device."* |
| **Device (mobile)** | `HotDice.DeviceTests` (#339, [ADR 0011](docs/decisions/0011-mobile-ui-test-driver.md)) | Only what the shell adds: cold launch without a blank WebView, static assets loading, a real-network SignalR round trip. One happy path per platform, driven with **Appium** against the WebView context. | Everything the layers above already prove. | *"Does the packaged app actually run on the platform?"* |

> **Device tier (#339):** the Appium harness (`tests/HotDice.DeviceTests`, kept out of `HotDice.sln`), a one-command local repro (`tests/scripts/device-happy-path.sh`), the evidence loop, the runbook ([`docs/mobile-device-testing.md`](docs/mobile-device-testing.md)), the per-PR gate on **Android and iOS** (`CI - Mobile Device UI`, still `continue-on-error`) and the **nightly breadth matrix** (`CI - Mobile Device Nightly`). The flip to **required** is the one open box on #339. The happy path proves launch → name → start → SignalR-pushed join → roll → set-aside → **keep** (the gate boots the backend with `Dice:Scripted=true` so slot 0 always scores; die faces aren't in the DOM — see ADR 0011). The gate's shell plumbing has its own tests (`tests/scripts/*.test.sh`), run in the preflight.

**Anti-patterns to avoid:**
- Re-asserting "can't roll out of turn" in `HotDice.WebTests` — already covered by the decider test. Integration should prove the rejection becomes an HTTP 400 with the right `ProblemDetails`, not re-prove the rule.
- Driving the BlazorState `Sender` inside a bUnit component test to set up state. Handler behaviour → `Handlers/` without bUnit. DOM → set state through the store and render.
- Adding a UI-side copy of a domain rule just to test it. The decider/`TurnActionPolicy` is the source of truth; the client surfaces the resulting error.

### Coverage: the new-code gate

Every line a PR **adds or changes**, in a file the device-free suites actually cover, must be tested
(`diff-cover`, fail-under 100%). It runs in `CI - Tests` on pull requests and is reproducible locally
with the same scripts:

```bash
bash tests/scripts/coverage.sh              # collect + HTML report + gate vs origin/main
FAST=1 bash tests/scripts/coverage.sh       # skip HotDice.WebTests (no Docker needed)
FAIL_UNDER=90 bash tests/scripts/coverage.sh   # loosen the threshold while iterating
```

If that passes locally and CI's gate fails, that's a bug in the setup, not in your change.

- **Scope is set by construction.** Files absent from every coverage report are not counted, so the
  gate never blocks a change it could not have measured — the MAUI shell (`HotDice.Shell`, built by a
  separate workflow and not exercised by these suites) and generated code are both out of scope.
- **What's measured** is listed in [`coverage.runsettings`](coverage.runsettings): `HotDice`,
  `HotDice.Client`, `HotDice.Shared`, `HotDice.Infrastructure`, `WebApp`, `WebApp.Client`, `Blazor.Dice`.
  Generated code is excluded — nobody writes tests for it, and `verify-generated` / `verify-codegen`
  already fail on any drift from its source.
- **Coverlet takes one comma-separated list per element.** Repeating `<Include>` elements does *not*
  union them — it silently produces an **empty report**, which reads to a gate exactly like "all
  covered". This bit during setup; keep those lines single.
- The run also publishes a browsable HTML report as the `coverage-html-<run-id>` artifact.

### Layer-specific setup

#### Domain / decider tests (`HotDice.Tests`)
Pure decider tests live under `tests/HotDice.Tests/Features/<Command>/*DeciderShould.cs`. They arrange
state with **`GameState.Fold(...events)`** and assert the events `Decide(command, state)` emits — no host,
no mocks beyond `IRandom` where relevant. `Domain/*Should.cs` cover state/scoring/turn rules;
`GameTestAggregate.cs` is a test-only helper that drives `GameState.Fold` like an aggregate.

#### Integration tests (`HotDice.WebTests`) — Alba + TrackedSession
- **Collection fixtures** (`Harness/IntegrationCollections.cs`) — `AppFixture` boots the real `Program`
  once per collection as an **`IAlbaHost`**, on Postgres (`FARKLE_TEST_PG` or a Testcontainer), with a
  distinct Marten schema; `ResetAllData` between tests.
- **`HotDiceTestHost`** sets `Auth:RequireAuthorization=true`, points both stores at the test Postgres, and
  **`DisableAllExternalWolverineTransports()`** so cascaded broadcasts stay in-process for tracking.
- **`IntegrationTest`** base drives requests through the generated **Kiota client**; `TrackAsync(...)` =
  `Host.ExecuteAndWaitAsync(...)` (the **TrackedSession** — await outbox side effects deterministically,
  never `Task.Delay`). Assert both the HTTP result and `tracked.Executed.SingleMessage<GameNotifications.X>()`.
- **`Slices/`** — one test class per slice. `CrossCutting/WolverineConfigurationShould.cs` runs
  `codegen test` to compile every handler/endpoint (replaces the retired `AssertWolverineConfigurationIsValid`).

#### E2E tests (`HotDice.E2eTests`)
Playwright drives two browser contexts (Alice + Bob) through the happy path until a win, against a real
host on Postgres (`E2eWebAppFactory` — no ESDB). Records a `.webm` per session; captures structured logs.
Waits for WASM hydration before interacting.

#### Storyboard screenshots (`HotDice.E2eTests`, `Category=Storyboard`)
Multi-viewport screenshots of the opening flow, tagged `[Trait("Category","Storyboard")]`. Deterministic dice
come from a `ScriptedRandom` on the `IRandom` DI seam. Frames land in `test-results/storyboard/{step}-{viewport}.png`.

**The loop for iterating on UI changes locally:**
```bash
dotnet build tests/HotDice.E2eTests/HotDice.E2eTests.csproj
PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH=/usr/bin/microsoft-edge \
  dotnet test tests/HotDice.E2eTests/HotDice.E2eTests.csproj --no-build --filter "Category=Storyboard"
```
- **Chromium in restricted sandboxes:** the Playwright CDN is blocked; install Edge from `packages.microsoft.com` and point the fixture at it via `PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH`.
- **No-scroll check:** the capture is full-page, so a frame's PNG height *equal to* the viewport height (mobile 844 / medium 800 / large 1080) means it fits; greater means it scrolls.

#### SPA Tests (`HotDice.SpaTests`)
- **`Components/`** — bUnit component tests (`GameBunitContext` registers MudBlazor, BlazorState, mocked services). DOM + interaction dispatch.
- **`Handlers/`** — plain xUnit against `Handler` classes (`HandlerTestContext`). State-after-action.
- `Services/` covers the client `IGameService` adapter (mocked HTTP). `Architecture/` holds component invariants.

---

## Important Implementation Notes

### Privacy policy and support pages (Refs #341)
`/privacy` and `/support` (`src/HotDice.Ui/Pages/Legal/`) are the public URLs the app-store listings
point at. The policy is written from what the code actually collects, so **any change to what the app
collects, stores, logs, or sends to a third party (telemetry, cookies/storage keys, fonts, CDNs) must
update `PrivacyPolicy.razor` in the same PR** — and the store data-safety answers with it. Facts only
the owner can supply (operator, contact email, jurisdiction, region, retention, audience, effective
date) live in `OwnerDetails.cs`; while any is `null` the page shows highlighted placeholders and a
draft notice. These pages may scroll vertically (the no-scroll rule is for game screens).

### Observability / Telemetry (#33, #216, #305, #242)
Telemetry goes to Application Insights via the **Azure Monitor OpenTelemetry distro**, keyed off `APPLICATIONINSIGHTS_CONNECTION_STRING` (injected in Azure from `infra/modules/workload.bicep`); absent locally → console only, **no crash** (`AddHotDiceTelemetry` in `src/WebApp/Telemetry/` is a no-op without it).
1. **Traces + metrics** — `UseAzureMonitor(...)` collects HTTP requests, HttpClient + Npgsql dependencies, and the **Marten + Wolverine trace sources and meters**. Wolverine carries the trace context through the outbox, so the async broadcast/telemetry handlers correlate back to the request that produced the event.
2. **Logs** — Serilog owns the console; `UseSerilog(..., writeToProviders: true)` forwards to the OTel logging provider → AI. Domain-event logs (from `GameTelemetryHandler`, tagged `EventType`) are promoted to AI **`customEvents`** named `HotDice.<EventType>` by `DomainEventLogProcessor`.
3. **Browser/UI** — the AI JavaScript SDK is rendered into `src/WebApp/Components/App.razor` when the connection string is present.

`GameTelemetryHandler` (`src/HotDice/Application/`) is a Wolverine handler on the committed notifications: `SliceOutcome` stamps each with the stream versions the command appended (`GameState.Version`), and the handler re-reads exactly those events and logs them through the pure, unit-tested `GameTelemetry.Log`; a rejected command cascades `CommandRejected` and is logged under its rule name (#242). The real-time client signals (skew-corrected broadcast latency, connection health, resync recovery) and their saved queries are in [`docs/telemetry/realtime-signals.md`](docs/telemetry/realtime-signals.md). **Always use structured properties** (`{gameId}`, `{playerId}`, `{@GameEvent}`) — never string interpolation — and **never log passwords or tokens**.

**Reading it (#224):** the saved usage / diagnostics / performance KQL lives in [`docs/telemetry/`](docs/telemetry/README.md) and is provisioned as the *HotDice telemetry* Azure Monitor Workbook by `infra/modules/telemetry-workbook.bicep`, which loads those same `.kql` files. The catalogue lists every emitted signal with its source file and the known gaps. `tests/scripts/telemetry-queries.test.sh` keeps queries, catalogue and workbook in step.

### Critter Stack registration (`AddHotDiceCritterStack`)
`src/HotDice/CritterStackServiceExtensions.cs` wires the stack:
```csharp
services.AddMarten(opts =>
{
  opts.Connection(connectionString);
  opts.Events.StreamIdentity = StreamIdentity.AsString;             // "game-{code}" (ADR 0002)
  opts.Projections.Snapshot<GameState>(SnapshotLifecycle.Inline);   // self-aggregating read model, no daemon
  opts.UseSystemTextJsonForSerialization(o => o.Converters.Add(new SmartEnumValueConverter<DieValue,int>()));
}).IntegrateWithWolverine();                                        // Marten backs the Wolverine outbox

services.AddWolverine(opts =>
{
  opts.Policies.AutoApplyTransactions();
  opts.Discovery.IncludeAssembly(typeof(CritterStackServiceExtensions).Assembly);
  if (lightweight) opts.Durability.Mode = DurabilityMode.MediatorOnly;   // NSwag: boot without a live DB
});
```
`GameState` is an **`Inline`** snapshot (read-your-own-writes) — there is **no async daemon**. The
game-history read model (`Features/GetGameHistory/GameSummaryProjection`, #391) is also `Inline`: it folds
each stream through `GameState.Fold` plus event timestamps, and a game counts as finished when it reaches
`GameStage.Finished`. Streams stored before a projection existed are back-filled with
`dotnet run --project src/WebApp -- projections rebuild`. New domain
services go in `HotDiceModuleServiceExtensions` (`IGameCreator`, `IRandom`, `GameNotifier`, `IFeedbackWriter`);
`SetUpHotDiceModule()` is now a no-op (the Eventuous `TypeMap` bootstrap is gone).

### Optimistic-concurrency retry (#310)
Concurrent writes to the same `game-{id}` stream trip Marten's optimistic-concurrency check
(`JasperFx.ConcurrencyException`). **Wolverine's `OnException`/`RetryWithCooldown` retry policies do NOT
apply to Wolverine.HTTP endpoints** — only to the message bus. So the retry is a small ASP.NET
middleware in `Program.cs` that catches the exception and re-executes the request (short backoff, body
buffered, guarded by `!Response.HasStarted`); the retried endpoint re-fetches the advanced stream and
re-runs the decider. See ADR 0004's concurrency note; guarded by `CrossCutting/ConcurrencyShould.cs`.

### Wolverine.HTTP + codegen
`Program.cs` calls `AddWolverineHttp()` and `MapWolverineEndpoints(...)`. `AddJasperFx(...)` sets
`opts.ApplicationAssembly = typeof(Program).Assembly` (the committed generated code lives in the **WebApp**
host assembly, not `HotDice`), Production → `TypeLoadMode.Static` (+ `AssertAllPreGeneratedTypesExist`),
Development/tests/NSwag → `Dynamic`. The host entrypoint is `return await app.RunJasperFxCommands(args);`.
`ConfigureHttpJsonOptions(... NumberHandling = Strict)` keeps ints typed so the OpenAPI doc → Kiota stays correct.

### NSwag environment (OpenAPI extraction)
`verify-generated` boots the host in the **`NSwag`** environment with `GenerateSwagger=true` to extract the
OpenAPI doc. There, `AddHotDiceCritterStack(lightweight: true)` → Wolverine mediator-only + lazy Marten, so it
boots **without a live database**; codegen stays `Dynamic`. Don't break the `IsEnvironment("NSwag")` guards.

### Pinned / notable versions
- **Marten** `9.23.0`, **Wolverine** `6.28.2` (`WolverineFx.Marten`, `WolverineFx.Http`, `WolverineFx.RuntimeCompilation`, `WolverineFx.Http.FluentValidation` — keep the family on one version) — the Critter Stack.
- **Kiota** `1.31.1` (pinned in `.config/dotnet-tools.json`) — the deliberately-pinned tool; needs the .NET 8 SDK.
- OpenAPI is the **built-in** `Microsoft.AspNetCore.OpenApi` (NSwag/Swashbuckle removed from the runtime path; the old `Microsoft.OpenApi` CVE pin is gone — `Microsoft.AspNetCore.OpenApi` 10.0.16 brings a patched one itself).
- **ASP.NET packages** are kept on one servicing release (`10.0.16`) — bumped one at a time they fail restore with package-downgrade errors (NU1605). `Microsoft.Bcl.Cryptography` is pinned in `WebApp.csproj` for a CVE (transitive via JwtBearer → `Microsoft.IdentityModel`).

---

## Generated Files Policy

**Never hand-edit these files** — they are auto-generated and any manual changes will be overwritten:

- `src/WebApp.Client/swagger.json` — the OpenAPI doc, generated from the ASP.NET app (built-in `Microsoft.AspNetCore.OpenApi`, extracted via `GetDocument` with `-p:GenerateSwagger=true`)
- `src/HotDice.ApiClient/**` — generated by Kiota from `swagger.json` (single shared client used by both `WebApp.Client` and `HotDice.WebTests`)
- `src/WebApp/Internal/Generated/**` — JasperFx/Wolverine pre-generated handler + HTTP-endpoint code (#305). Production loads it via `TypeLoadMode.Static` for a fast cold start; dev/tests/NSwag regenerate in-memory (`Dynamic`).

After any API-contract change (edit a DTO in `src/HotDice.Shared/Contracts/` or a route), **regenerate `swagger.json` + the Kiota client and commit** — CI's `verify-generated` fails on drift. Commands: [`docs/api-client-generation.md`](docs/api-client-generation.md).

After changing a Wolverine handler or endpoint (adding/removing a slice, changing a signature), **regenerate the codegen and commit**: `dotnet run --project src/WebApp --no-launch-profile -- codegen write` (runs in the NSwag env — no database). CI's `verify-codegen` fails if `src/WebApp/Internal/Generated` drifts.

---

## Common Workflows

### Adding a slice (a new game command)
See the end-to-end walkthrough in
[`docs/critter-stack-onboarding.md` §7](docs/critter-stack-onboarding.md). In short:
1. `Features/<Command>/` folder; add the command record as `Features/<Command>/<Command>Command.cs`.
2. Add the event(s) to `GameEvents.cs` + a `Handle`/`Apply`/`Fold` case in `GameState.cs`.
3. **Decider test first** (`tests/HotDice.Tests/Features/<Command>/`), then the pure `Decide`.
4. `<Command>Endpoint.cs` — `[WolverinePost]` + `[WriteAggregate(FromMethod = nameof(StreamId))]`, error→400, tuple return.
5. Response DTO in `HotDice.Shared/Contracts` + a mapper under `Features/Responses/`.
6. Integration test in `tests/HotDice.WebTests/Slices/` (use `TrackAsync` if it broadcasts).
7. Regenerate: `codegen write`; and if the contract changed, `swagger.json` + the Kiota client.

### Adding validation to a slice
Add a `Validator` primitive in `GameValidator.cs`, compose it with `.And()` in the decider, and on failure
return an `IErrorEvent` — the endpoint maps the first one to a 400 `ProblemDetails`.

### Extending game state
Add a property to the `GameState` record, a `Handle<Event>` static, **and** wire it in **both** the Marten
convention (`Create`/`Apply(<Event>)`) **and** the pure `Fold` switch, so replay and deciders/tests agree.

### Adding/changing real-time updates
Add a record to `Features/GameNotifications.cs`, return it from the slice endpoint, add a `Handle(...)` in
`GameBroadcastHandler`, have `GameNotifier` push the new message through `IHubContext<GameHub>`, and add the
client `.On<T>("MessageName", …)` listener + BlazorState action.

---

## Troubleshooting

### E2E Tests Time Out on WASM Hydration
- Ensure Postgres is up: `docker-compose ps`
- Check the browser console / `e2e-logs` artifact for JS errors
- Slow machines may need a longer hydration wait in the test

### Marten / Postgres connection failed
Verify the Postgres connection string in `appsettings.Development.json` and that Postgres is running
(`docker-compose up -d`). Marten auto-creates its schema on boot; there's no separate event-store service.
Inspect the resolved config with `dotnet run --project src/WebApp -- describe`.

### Identity migration issues
```bash
dotnet ef database drop   -p src/HotDice.Infrastructure/HotDice.Infrastructure.csproj -s src/WebApp/WebApp.csproj -f
dotnet ef database update -p src/HotDice.Infrastructure/HotDice.Infrastructure.csproj -s src/WebApp/WebApp.csproj
```
The app re-seeds `player1@email.com` on startup if missing. (Only Identity uses EF migrations; Marten schema is self-managed.)

---

## Contributing & PR Standards

- **Warnings as errors**: all compiler warnings must be resolved.
- **Event versioning**: never modify a stored V1 event; create a V2 with the new schema.
- **Generated files**: regenerate + commit `swagger.json` + `HotDice.ApiClient/` after a contract change, and `Internal/Generated` after a handler/endpoint change (CI's `verify-generated` + `verify-codegen` enforce both).
- **Decider purity**: keep `Decide` free of Marten/Wolverine/ASP.NET/Npgsql — the arch-test enforces it.
- **Slice isolation**: a slice may use the shared kernel + application layer, but must not reach another slice, Infrastructure, or the host.
- **Test coverage**: new domain logic needs a decider/unit test; new slices need an integration test; new features need at least one E2E happy-path test.
- **UI changes**: verify with the storyboard capture and keep the no-scroll constraint at all three viewports; style via component-scoped CSS (`::deep` for MudBlazor children), not inline styles, and don't rename button labels the tests select by text.
- **Evidence the change**: close every user-facing change with visual proof of the real thing running, attached to the PR — the storyboard frames on web, and (mobile, #339) the device happy path's screenshots + video for Android and iOS via the `CI - Mobile Device UI` PR comment. Actually open the artifact and confirm the change is visible; a green test with a blank recording proves nothing.
- **Close issues via PR**: every PR that resolves an issue MUST include `Closes #<issue>` (or `Fixes #<issue>`) in the body. A bare `#N` is not enough — the keyword is required.
- **TDD commit convention** (Red–Green):
  - **Commit 1 (Red):** failing tests only — must fail before the fix.
  - **Commit 2+ (Green):** implementation that makes them pass. Never mix test and fix changes in one commit.
- **Test-first on touched code**: before modifying *existing* code, add the missing tests that characterize its current behaviour and get them green **on the existing code** — then make the change. This protects what you touch, not only what you add. New code still follows the normal Red→Green.
- **Fixing a bug: reproduce first**: drive every defect from a failing test through a real entry point, confirm it fails for the *actual* reason, apply the smallest fix, and keep the reproduction as a permanent regression test. Never patch blind.
- **PR template**: `.github/pull_request_template.md` renders this list as the Definition of Done on every PR. Leave a box unticked with a one-line note rather than ticking it optimistically.
- **Report faithfully**: if a test failed, say so with the output; if a step was skipped, say that. A PR's Verification section describes what was actually exercised — never "tests pass" when they weren't run.

### Test hygiene

- **Deterministic only** — no `DateTime.Now`, `Random`, or `Thread.Sleep` in a test; use the injected `TimeProvider`/`IRandom` seam and poll rather than sleep. A flaky test is a broken test.
- **One behaviour per test**, arrange-act-assert, named `Method_State_ExpectedResult` (or the `…Should` convention the existing suites use).
- **Builders over inline setup** (AutoFixture/harnesses already in `tests/`), and **no shared mutable state** between tests.
- **Pick the lowest layer that can catch the bug** — reserve the slower layers for what only they can prove (see [Testing Patterns](#testing-patterns)).

### Autonomy boundaries (for AI agents)

Proceed without asking on reversible, in-scope work. **Stop and ask first** before:

- database or event-schema changes (including a new stored event version),
- exposing a new public HTTP endpoint or changing an existing contract,
- adding a dependency (NuGet/npm) or upgrading a pinned one,
- destructive or irreversible operations — data deletes, force-push, rewriting history, infra teardown,
- anything touching auth, security, or secrets.

When in doubt, do the reversible part and ask about the rest — don't stall the whole task on one question.

---

## Agent Workflow for Features

> Repo-scoped commands in `.claude/commands/` encode this workflow: **`/new-story <issue#> <description>`**
> (branch from fresh `origin/main`, restate the acceptance criteria, record `Closes #N`) and **`/pr`**
> (review the diff, fill the Definition-of-Done template, open and subscribe). **`/verify [claim]`** runs the
> fast gate, launches the affected target against a local backend, drives the flow the change touches, and
> reports each step as passed / failed / skipped (mirrored for other agents in `.agents/skills/verify/`).
>
> **Test-on-edit Stop hook** (`.claude/hooks/test-on-edit.sh`, wired in `.claude/settings.json`): at the end
> of every turn it runs the fast test projects your uncommitted `.cs`/`.razor`/`.csproj` changes can affect
> (never WebTests, E2E or device tests) and feeds a red result back as a blocking message. It is silent when
> nothing relevant changed, reports each tree state once, never re-blocks an identical failure, and only
> *warns* on a missing SDK, a NuGet restore/audit failure or a timeout. Disable with `HOTDICE_TEST_ON_EDIT=0`;
> pass extra `dotnet test` args with `HOTDICE_TEST_ON_EDIT_ARGS`. A red block from it is real feedback: fix it,
> or tell the user why it is not caused by your change.

### Starting a New Feature
Always sync with the latest `main` first, then branch from it:
```bash
git checkout main && git pull origin main
```
Never start new work from a stale or unrelated branch. Branch naming: `feature/<issue#>-<kebab-description>`, so `/pr` can derive the `Closes #N` link.

### PR & CI Loop
1. **Write the decider/E2E tests** for the happy path before/alongside the implementation.
2. **Open a PR** targeting `main` once the feature and tests are committed.
3. **Subscribe to PR activity** with `subscribe_pr_activity` immediately after opening so CI results and review comments arrive automatically — do not poll.
4. **Wait for CI**. The relevant signals are the `test`, `verify-codegen`/`verify-generated`, and `e2e` jobs:
   - Pass → wait for the PR to be **merged** before starting the next feature.
   - Fail → diagnose from the PR comment / artifacts and push a fix.

### 5-Commit Limit
If E2E tests are still failing after **5 commits** on the PR branch: close the PR, delete the branch, open a new issue (or comment on the originating one) summarizing the intended implementation, each approach tried and why it failed (with TRX/log error messages), and the still-failing test(s) with the last failure reason — then stop and leave the summary for a fresh start.
