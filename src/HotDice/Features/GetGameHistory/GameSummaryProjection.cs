using JasperFx.Events;
using Marten;
using Marten.Events.Aggregation;
using static HotDice.Domain.GameAggregate.GameEvents;

namespace HotDice.Features.GetGameHistory;

// #391 — keeps one GameSummary per "game-{code}" stream. Registered Inline (like the GameState
// snapshot), so a finished game is in the history as soon as the winning pass commits, with no async
// daemon to run.
//
// Streams that predate this projection:
//  * a game still in play catches up by itself — its first new event finds no summary, so the
//    summary is first folded from the stream's committed history (see EvolveAsync);
//  * a game that finished before the projection existed gets no new events, so it is back-filled
//    by a rebuild: `dotnet run --project src/WebApp -- projections rebuild`.
public class GameSummaryProjection : SingleStreamProjection<GameSummary, string>
{
  private const string GameStreamPrefix = "game-";

  public override async ValueTask<GameSummary?> EvolveAsync(
    GameSummary? snapshot, string id, IQuerySession session, IEvent e, CancellationToken cancellation)
  {
    // The event store also holds non-game streams (e.g. "feedback-{session}"); they aren't games.
    if (!id.StartsWith(GameStreamPrefix, StringComparison.Ordinal))
      return null;

    if (snapshot is null && e.Data is not V1.GameStarted)
    {
      // Inline appends don't carry a stream version yet, so take the stream's committed events up to
      // this one by id (during a rebuild the stream already contains it; inline, it isn't committed).
      var history = await session.Events.FetchStreamAsync(id, token: cancellation);
      snapshot = history
        .TakeWhile(x => x.Id != e.Id)
        .Aggregate(snapshot, (s, x) => GameSummary.Next(s, x.Data, x.Timestamp));
    }

    var next = GameSummary.Next(snapshot, e.Data, e.Timestamp);
    return next.Code == 0 ? null : next;   // never store a summary for a stream with no GameStarted
  }
}
