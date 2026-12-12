using HotDice.Application;
using HotDice.Domain.GameAggregate;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine.Marten;

namespace HotDice.Features;

/// <summary>
/// Centralizes the validation-as-events → HTTP contract every mutating slice shares (ADR 0004). The
/// pure decider stays the single source of truth for the rules; this just removes the identical
/// error→400 / append / notify plumbing that was copy-pasted into all seven slice endpoints.
///
/// Given the loaded aggregate, the events a decider produced, a success mapper, and the broadcast
/// notification: if the decider emitted an <see cref="IErrorEvent"/>, surface the first one as a 400
/// ProblemDetails, append nothing, broadcast nothing, and cascade a
/// <see cref="GameNotifications.CommandRejected"/> for the telemetry instead; otherwise append the
/// events, fold them onto the loaded state (stamped with its post-append version, #422), map the 200 response, and cascade the notification —
/// stamped with the stream versions being appended — for the outbox to publish after the commit.
/// </summary>
public static class SliceOutcome
{
  public static (Results<Ok<TResponse>, ProblemHttpResult>, Events, TNotification?, GameNotifications.CommandRejected?)
    From<TResponse, TNotification>(
      GameState state,
      IEnumerable<object> decided,
      Func<GameState, TResponse> map,
      TNotification notification)
    where TResponse : notnull
    where TNotification : GameNotifications.GameNotification
  {
    var events = decided as object[] ?? decided.ToArray();

    if (events.OfType<IErrorEvent>().FirstOrDefault() is { } error)
    {
      var rule = error.GetType().Name;
      return (TypedResults.Problem(statusCode: 400, title: rule), new Events(), null,
        new GameNotifications.CommandRejected(state.Code, GameTelemetry.PlayerIdOf(error), rule));
    }

    return (TypedResults.Ok(map(AfterAppend(state, events))), new Events(events),
      StampCommittedRange(notification, state, events.Length), null);
  }

  // #422 — the response is built in memory from the loaded state, not re-read, and the pure Fold
  // leaves Version alone; so stamp the version the stream reaches once these events are appended,
  // the same version the broadcast's re-read will carry. A snapshot stored before Version existed
  // (0 on a stream that exists) leaves it unknown (0) rather than a guess the client would trust.
  private static GameState AfterAppend(GameState state, object[] events) =>
    GameState.Fold(state, events) with
    {
      Version = state.Version == 0 && state.Code != 0 ? 0 : state.Version + events.Length,
    };

  // The appended events take the versions after the loaded one. A snapshot stored before Version
  // existed reads back as 0 for a stream that does exist (Code != 0); its range would be a guess, so
  // it is left unknown (0) and the telemetry skips it rather than log the wrong events.
  private static TNotification StampCommittedRange<TNotification>(TNotification notification, GameState state, int count)
    where TNotification : GameNotifications.GameNotification
  {
    if (count == 0 || (state.Version == 0 && state.Code != 0))
      return notification;

    GameNotifications.GameNotification stamped = notification with
    {
      FirstVersion = state.Version + 1,
      LastVersion  = state.Version + count,
    };
    return (TNotification)stamped;
  }
}
