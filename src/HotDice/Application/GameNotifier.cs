using System.Diagnostics;
using HotDice.Domain.GameAggregate;
using HotDice.Features;
using HotDice.Realtime;
using Marten;
using Microsoft.AspNetCore.SignalR;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.Application;

// Post-commit real-time broadcast (ADR 0004/0005). Loads the up-to-date GameState snapshot from Marten
// and pushes the SignalR message straight through IHubContext — no IGameEventBroadcaster port. Since
// #303 it is driven by GameBroadcastHandler, which consumes the GameNotifications cascaded by the
// Wolverine.HTTP endpoints via the Marten outbox — so it runs only after the event append commits
// ("never broadcast a rolled-back write"). ADR 0005: the core embraces SignalR directly, the same way
// it already embraces Marten/Wolverine — the port was ceremony with a single implementation.
public sealed class GameNotifier(IQuerySession query, IHubContext<GameHub> hub, TimeProvider clock)
{
  public Task LobbyChangedAsync(int gameId, CancellationToken ct) =>
    WithState(gameId, ct, s => Send(gameId, "PlayerJoined", new TimedLobbyState(LobbyMapper.ToLobbyState(s), Now), ct));

  public Task GameBeganAsync(int gameId, CancellationToken ct) =>
    WithState(gameId, ct, s => Send(gameId, "GameBegan", new TimedLobbyState(LobbyMapper.ToLobbyState(s), Now), ct));

  public Task DiceRolledAsync(int gameId, CancellationToken ct) =>
    WithState(gameId, ct, s => Send(gameId, "DiceRolled", new TimedGameState(GameStateMapper.ToGameState(s), Now), ct));

  public Task TableChangedAsync(int gameId, CancellationToken ct) =>
    WithState(gameId, ct, s => Send(gameId, "TableChanged", new TimedGameState(GameStateMapper.ToGameState(s), Now), ct));

  public Task TurnChangedAsync(int gameId, int playerId, CancellationToken ct) =>
    WithState(gameId, ct, s => Send(gameId, "TurnChanged", new TimedPassTurn(PassTurnMapper.ToPassTurnResponse(s, playerId), Now), ct));

  // #242 — the server's send time (Unix ms, server clock), stamped as the broadcast leaves.
  private long Now => clock.GetUtcNow().ToUnixTimeMilliseconds();

  public Task PlayerAbandonedAsync(int gameId, int playerId, CancellationToken ct) =>
    WithState(gameId, ct, s => Send(gameId, "PlayerAbandoned", new TimedPlayerAbandoned(AbandonGameMapper.ToPlayerAbandonedResponse(s, playerId), Now), ct));

  private Task Send(int gameId, string message, object payload, CancellationToken ct) =>
    hub.Clients.Group($"game-{gameId}").SendAsync(message, payload, OriginatingTraceId(), ct);

  // #221 — the originating command's trace id (the App Insights operation_Id). At broadcast time
  // Activity.Current is the consumer.GameBroadcasts span, which shares the command's trace (#241), so
  // its TraceId is exactly the id the client links its UI update to. Null when tracing is off.
  private static string? OriginatingTraceId() => Activity.Current?.TraceId.ToString();

  private async Task WithState(int gameId, CancellationToken ct, Func<GameState, Task> broadcast)
  {
    var state = await query.LoadAsync<GameState>($"game-{gameId}", ct);
    if (state is not null) await broadcast(state);
  }
}

// #242 — the broadcast payloads with one more JSON property, sentAtMs: the server's send time, which
// the client turns into broadcast→receive latency after correcting for the clock offset it measures
// with the hub's ServerTime method (HotDice.Client.Realtime.BroadcastClock). It rides INSIDE the
// payload rather than as another SignalR argument because a client built before it — a web tab left
// open across a deploy, an installed app — binds exactly two arguments and SignalR would drop the
// whole message; an unknown JSON property it simply ignores. SignalR serializes the runtime type, so
// these server-only subtypes add the property without touching the shared HTTP contracts.
internal sealed record TimedLobbyState : LobbyStateResponse
{
  public TimedLobbyState(LobbyStateResponse payload, long sentAtMs) : base(payload) => SentAtMs = sentAtMs;
  public long SentAtMs { get; }
}

internal sealed record TimedGameState : GameStateResponse
{
  public TimedGameState(GameStateResponse payload, long sentAtMs) : base(payload) => SentAtMs = sentAtMs;
  public long SentAtMs { get; }
}

internal sealed record TimedPassTurn : PassTurnResponse
{
  public TimedPassTurn(PassTurnResponse payload, long sentAtMs) : base(payload) => SentAtMs = sentAtMs;
  public long SentAtMs { get; }
}

internal sealed record TimedPlayerAbandoned : PlayerAbandonedResponse
{
  public TimedPlayerAbandoned(PlayerAbandonedResponse payload, long sentAtMs) : base(payload) => SentAtMs = sentAtMs;
  public long SentAtMs { get; }
}
