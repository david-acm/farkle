namespace HotDice.Features;

// #303 — post-commit broadcast notifications. A Wolverine.HTTP endpoint returns one of these as a
// cascading message alongside its events; Wolverine's Marten outbox publishes it only after the event
// append commits, and GameBroadcastHandler (application layer) turns it into the SignalR push. This
// replaces the old inline "call GameNotifier after InvokeAsync" step and moves the broadcast onto the
// outbox — delivering the broadcast half of #305 as a side effect of the #303 endpoint collapse.
//
// They live in HotDice.Features (not Application) so the slice endpoints can return them without the
// slices depending on the application layer (the vertical-slice guardrail).
public static class GameNotifications
{
  /// <summary>
  /// Every notification of a committed change. Besides the game it names the stream versions the
  /// command appended (<see cref="FirstVersion"/>..<see cref="LastVersion"/>, stamped once by
  /// <see cref="SliceOutcome"/>), so <c>GameTelemetryHandler</c> can re-read exactly the events that
  /// committed and log them (#242). Zero means "unknown" and is skipped by the telemetry.
  /// </summary>
  public abstract record GameNotification(int GameId)
  {
    public long FirstVersion { get; init; }
    public long LastVersion  { get; init; }
  }

  // #242 — a new game's stream was created (GameStarted). Nobody is in the game yet, so nothing is
  // broadcast; it exists so the creation reaches the domain-event telemetry like every other change.
  public record GameCreated(int GameId) : GameNotification(GameId);

  public record LobbyChanged(int GameId) : GameNotification(GameId);
  public record GameBegan(int GameId) : GameNotification(GameId);
  public record DiceRolled(int GameId) : GameNotification(GameId);
  public record TableChanged(int GameId) : GameNotification(GameId);
  public record TurnChanged(int GameId, int PlayerId) : GameNotification(GameId);
  public record PlayerAbandoned(int GameId, int PlayerId) : GameNotification(GameId);

  /// <summary>
  /// #242 — a command the decider rejected (validation-as-events). Nothing is appended, so nothing
  /// commits for the telemetry to re-read; this carries the rule's name (the error event's type
  /// name, also the 400's ProblemDetails title) and the seat that tried, flattened to primitives so
  /// it is safe on any transport.
  /// </summary>
  public record CommandRejected(int GameId, int? PlayerId, string Rule);
}
