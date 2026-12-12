using HotDice.Features;
using Marten;
using Microsoft.Extensions.Logging;

namespace HotDice.Application;

/// <summary>
/// #242 — restores server-side domain-event telemetry on the Critter Stack (ADR 0004 deferred it).
/// A Wolverine handler on the same post-commit notifications <see cref="GameBroadcastHandler"/>
/// consumes: they ride the Marten outbox, so this only ever runs for a command whose events actually
/// committed. Each notification names the stream versions its command appended; the handler re-reads
/// exactly those events from Marten and logs each through the unchanged <see cref="GameTelemetry.Log"/>
/// (with the event's global sequence as its position), which <c>DomainEventLogProcessor</c> turns into
/// a <c>HotDice.&lt;EventType&gt;</c> custom event. Rejected commands append nothing, so they arrive as
/// <see cref="GameNotifications.CommandRejected"/> and are logged directly.
///
/// Wolverine combines this with <see cref="GameBroadcastHandler"/> into one chain per notification, so
/// the TrackedSession still sees one execution per message.
/// </summary>
public static class GameTelemetryHandler
{
  public static Task Handle(GameNotifications.GameCreated msg, IQuerySession query, ILogger<GameTelemetryMarker> logger, CancellationToken ct)
    => LogCommittedAsync(msg, query, logger, ct);

  public static Task Handle(GameNotifications.LobbyChanged msg, IQuerySession query, ILogger<GameTelemetryMarker> logger, CancellationToken ct)
    => LogCommittedAsync(msg, query, logger, ct);

  public static Task Handle(GameNotifications.GameBegan msg, IQuerySession query, ILogger<GameTelemetryMarker> logger, CancellationToken ct)
    => LogCommittedAsync(msg, query, logger, ct);

  public static Task Handle(GameNotifications.DiceRolled msg, IQuerySession query, ILogger<GameTelemetryMarker> logger, CancellationToken ct)
    => LogCommittedAsync(msg, query, logger, ct);

  public static Task Handle(GameNotifications.TableChanged msg, IQuerySession query, ILogger<GameTelemetryMarker> logger, CancellationToken ct)
    => LogCommittedAsync(msg, query, logger, ct);

  public static Task Handle(GameNotifications.TurnChanged msg, IQuerySession query, ILogger<GameTelemetryMarker> logger, CancellationToken ct)
    => LogCommittedAsync(msg, query, logger, ct);

  public static Task Handle(GameNotifications.PlayerAbandoned msg, IQuerySession query, ILogger<GameTelemetryMarker> logger, CancellationToken ct)
    => LogCommittedAsync(msg, query, logger, ct);

  public static void Handle(GameNotifications.CommandRejected msg, ILogger<GameTelemetryMarker> logger)
    => GameTelemetry.LogRejected(logger, msg);

  private static async Task LogCommittedAsync(
    GameNotifications.GameNotification msg, IQuerySession query, ILogger logger, CancellationToken ct)
  {
    if (msg.FirstVersion < 1 || msg.LastVersion < msg.FirstVersion)
      return; // range unknown (a pre-Version snapshot) — log nothing rather than the wrong events

    var events = await query.Events.FetchStreamAsync(
      $"game-{msg.GameId}", version: msg.LastVersion, fromVersion: msg.FirstVersion, token: ct);

    foreach (var e in events)
      GameTelemetry.Log(logger, msg.GameId, e.Data, (ulong)e.Sequence);
  }
}

/// <summary>
/// The logger category for domain-event telemetry (<c>HotDice.Application.GameTelemetryMarker</c>).
/// A static handler class cannot be a generic type argument, so this empty type names the category.
/// </summary>
public sealed class GameTelemetryMarker;
