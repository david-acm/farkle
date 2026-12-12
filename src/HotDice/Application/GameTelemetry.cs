using Microsoft.Extensions.Logging;
using V1 = HotDice.Domain.GameAggregate.GameEvents.V1;
using V2 = HotDice.Domain.GameAggregate.GameEvents.V2;

namespace HotDice.Application;

/// <summary>
/// #33 — emits one structured log event per committed domain event, so every game action
/// (roll, keep, pass, join, win, and rejected commands) lands in Azure Monitor / Application
/// Insights as a queryable custom event. Pure and infra-free: it takes an <see cref="ILogger"/>
/// and the event, so it's trivially unit-testable; the Wolverine handler wiring lives in
/// <see cref="GameTelemetryHandler"/> (#242: committed events re-read after the outbox commit, and
/// rejected commands from <see cref="Features.GameNotifications.CommandRejected"/>).
///
/// Structured properties (EventType, GameId, PlayerId, Position, and the destructured GameEvent)
/// are used instead of string interpolation so they stay queryable in Azure Monitor. GameId and
/// PlayerId are promoted to top-level dimensions (#219) so usage can be sliced by game and by
/// player/seat without parsing the destructured event. Domain events never carry secrets; the one
/// piece of user-typed text they carry, a player's display name, is dropped before attaching (#242).
/// </summary>
internal static class GameTelemetry
{
  public static void Log(ILogger logger, int gameId, object @event, ulong position) =>
    logger.LogInformation(
      "Game event {EventType} for game {GameId} player {PlayerId} at position {Position} {@GameEvent}",
      @event.GetType().Name, gameId, PlayerIdOf(@event), position, WithoutNames(@event));

  // #242 — a display name is free text the player typed, so it never leaves the server in telemetry.
  // The two events that carry one are attached with the name dropped (seats and colours stay);
  // every other event is attached as is.
  private static object WithoutNames(object @event) => @event switch
  {
    V1.PlayerJoined e => new { e.Id },
    V2.PlayerJoined e => new { e.Id, e.Color },
    V1.TurnPassed e   => new { e.PlayerId, PlayerOrder = e.PlayerOrder.Select(p => p.Id).ToArray(), e.GameScore },
    _                 => @event
  };

  /// <summary>
  /// #242 — a command the decider rejected. Same message template and property names as
  /// <see cref="Log"/>, so <c>DomainEventLogProcessor</c> promotes it to the custom event
  /// <c>HotDice.&lt;Rule&gt;</c> (e.g. <c>HotDice.PlayedOutOfTurn</c>) exactly like a committed event.
  /// Nothing was appended, so there is no position (null), and the rejection itself is attached as
  /// the destructured GameEvent.
  /// </summary>
  public static void LogRejected(ILogger logger, Features.GameNotifications.CommandRejected rejected) =>
    logger.LogInformation(
      "Game event {EventType} for game {GameId} player {PlayerId} at position {Position} {@GameEvent}",
      rejected.Rule, rejected.GameId, rejected.PlayerId, (ulong?)null, rejected);

  // PlayerId is named inconsistently across the events (PlayerId / Id / StartedByPlayerId /
  // TriedToPlay / Player); map each to a single queryable PlayerId dimension. Events with no
  // player (e.g. GameStarted) get null, which Azure Monitor records as an absent dimension.
  internal static int? PlayerIdOf(object @event) => @event switch
  {
    V1.PlayerJoined e         => e.Id,
    V2.PlayerJoined e         => e.Id,
    V1.GamePlayStarted e      => e.StartedByPlayerId,
    V1.DiceRolled e           => e.PlayerId,
    V2.DiceRolled e           => e.PlayerId,
    V1.DiceKept e             => e.PlayerId,
    V2.DiceKept e             => e.PlayerId,
    V1.DiceSetAside e         => e.PlayerId,
    V1.DiceReturned e         => e.PlayerId,
    V1.TurnPassed e           => e.PlayerId,
    V1.GameWon e              => e.PlayerId,
    V1.PlayedOutOfTurn e      => e.TriedToPlay,
    V1.RolledTwice e          => e.Player,
    V1.PassedWithoutRolling e => e.PlayerId,
    V1.DieNotAvailableToSetAside e => e.PlayerId,
    V1.DieNotSetAside e       => e.PlayerId,
    V1.OnlyHostCanStartGame e => e.PlayerId,
    V1.PlayerAbandoned e      => e.PlayerId,
    V1.PlayerNotInGame e      => e.PlayerId,
    _                         => null
  };
}
