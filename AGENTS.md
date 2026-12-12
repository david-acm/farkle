# HotDice Engineering Guidelines & Conventions

This file provides context and rules for agents working in this repository. HotDice is a .NET 10 sample application demonstrating Event Sourcing, CQRS, and vertical-slice architecture on the **Critter Stack** (Marten + Wolverine) with real-time multiplayer over SignalR.

For extensive deep-dives, consult [CLAUDE.md](file:///Users/davidchaparro/RiderProjects/Farkle-main/CLAUDE.md) and [docs/critter-stack-onboarding.md](file:///Users/davidchaparro/RiderProjects/Farkle-main/docs/critter-stack-onboarding.md).

---

## 1. Architectural Decisions (ADRs) Quick Reference

All architectural decisions are documented in [`docs/decisions/`](file:///Users/davidchaparro/RiderProjects/Farkle-main/docs/decisions/):

| ADR | Title & Status | Key Invariant / Takeaway |
|:---|:---|:---|
| [0001](file:///Users/davidchaparro/RiderProjects/Farkle-main/docs/decisions/0001-vertical-slices-and-pure-deciders.md) | Vertical slices with pure deciders *(Superseded by 0004)* | Pure deciders survive; framework isolation reversed. |
| [0002](file:///Users/davidchaparro/RiderProjects/Farkle-main/docs/decisions/0002-marten-stream-identity.md) | Marten stream identity *(Accepted)* | String key derived from game code: `"game-{code}"` (e.g. `"game-992615"`). |
| [0003](file:///Users/davidchaparro/RiderProjects/Farkle-main/docs/decisions/0003-marten-wolverine-integration-shape.md) | Marten + Wolverine shape *(Superseded by 0004)* | Spike findings on registration & gotchas. |
| [0004](file:///Users/davidchaparro/RiderProjects/Farkle-main/docs/decisions/0004-marten-native-domain.md) | Marten-native domain *(Accepted)* | `GameState` is the Marten aggregate snapshot. Endpoints use Wolverine.HTTP `[WriteAggregate]` route-binding directly into pure deciders. |
| [0005](file:///Users/davidchaparro/RiderProjects/Farkle-main/docs/decisions/0005-embrace-signalr-in-the-core.md) | Broadcast over SignalR from core *(Accepted)* | Direct Wolverine-cascaded SignalR notifications; dropped extraneous abstraction ports. |
| [0006](file:///Users/davidchaparro/RiderProjects/Farkle-main/docs/decisions/0006-merge-contracts-and-sharedkernel.md) | Merge Contracts + SharedKernel *(Accepted)* | Combined into `HotDice.Shared`. |
| [0007](file:///Users/davidchaparro/RiderProjects/Farkle-main/docs/decisions/0007-codegen-and-schema-ownership.md) | Codegen & Schema ownership *(Accepted)* | Marten owns Marten schema; EF owns ASP.NET Identity. Static codegen for production. |
| [0008](file:///Users/davidchaparro/RiderProjects/Farkle-main/docs/decisions/0008-mobile-via-maui-blazor-hybrid.md) | Mobile via .NET MAUI Blazor Hybrid *(Accepted)* | Shared UI via `HotDice.Ui` (Razor Class Library) for both WASM site and MAUI mobile shell. |
| [0009](file:///Users/davidchaparro/RiderProjects/Farkle-main/docs/decisions/0009-mobile-practice-port-for-hotdice.md) | Mobile practice port *(Accepted)* | Translation of CI, testing, and store practices from reference app. |
| [0010](file:///Users/davidchaparro/RiderProjects/Farkle-main/docs/decisions/0010-mobile-testability-architecture.md) | Mobile testability architecture *(Accepted)* | Fast desktop testing on shared core; thin MAUI host shell kept outside main `HotDice.sln`. |
| [0011](file:///Users/davidchaparro/RiderProjects/Farkle-main/docs/decisions/0011-mobile-ui-test-driver.md) | Mobile UI test driver *(Accepted)* | Appium driving platform WebView DOM for smoke validation. |

---

## 2. Core Engineering Conventions

### Vertical Slice Anatomy
* **Feature folder:** Each use case lives in `src/HotDice/<FeatureName>/` containing:
  1. Command / Request contract
  2. Pure Decider: `Decide(...)` static function returning domain events or errors
  3. Wolverine.HTTP Endpoint: Bound with `[WriteAggregate(FromMethod = nameof(StreamId))]`
  4. Response mapping
* **No artificial layers:** Do not invent repository, mediator, or handler abstractions between endpoints and Marten/Wolverine. Embrace framework features directly.

### TDD & Testing Standards
1. **Red $\rightarrow$ Green:** Strict commit cadence. Red commit (failing test only) must precede Green commit (implementation).
2. **Test Tiers:**
   * **Domain Unit Tests** (`tests/HotDice.Tests/`): Fast, in-memory tests of pure deciders and aggregate evolution.
   * **Integration Tests** (`tests/HotDice.WebTests/`): Wolverine Alba scenarios against Testcontainers PostgreSQL/Marten.
   * **UI Component Tests** (`tests/HotDice.SpaTests/`): bUnit component + BlazorState handler tests.
   * **Client core — the fast mobile tier** (`tests/HotDice.Client.Tests/`): app lifecycle + API client factory, device-free.
   * **E2E Tests** (`tests/HotDice.E2eTests/`): Playwright browser tests (+ `Category=Storyboard` screenshots).
   * **Device — the slow mobile tier** (`tests/HotDice.DeviceTests/`, outside `HotDice.sln`): Appium on a booted emulator/simulator via `tests/scripts/device-happy-path.sh`.
3. **Fast feedback tooling:** `.claude/hooks/test-on-edit.sh --affected` lists the fast test projects your uncommitted changes can affect (Claude Code runs them automatically as a Stop hook); the `verify` skill drives a change end to end; `tests/scripts/run-local.sh web|android|ios` runs the app against a local backend ([docs/mobile-local-loop.md](docs/mobile-local-loop.md)).
4. **Build Integrity:**
   * Always compile with **warnings as errors** (`TreatWarningsAsErrors=true`).
   * Do not ignore or suppress compiler warnings.

### Code Generation & Contracts
* OpenAPI specification: `/openapi/v1.json` generated from ASP.NET Core OpenApi.
* Typed Client: Generated by **Microsoft Kiota** into `src/HotDice.ApiClient/`.
* Wolverine / Marten Codegen: Pre-generated code committed in `Internal/Generated`. If endpoints change, verify with JasperFx CLI.

### Autonomy Boundaries
**Stop and ask the user before:**
* Adding or modifying database schemas or migrations.
* Introducing new external dependencies or NuGet packages.
* Modifying public API contracts or security/JWT configurations.
* Performing destructive git or filesystem operations.
* Adding AI/bot attribution to commits or PR descriptions (work is human-authored).
