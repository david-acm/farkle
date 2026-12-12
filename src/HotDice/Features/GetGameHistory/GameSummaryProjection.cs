using JasperFx.Events;
using Marten.Events.Aggregation;

namespace HotDice.Features.GetGameHistory;

// #391 — keeps one GameSummary per "game-{code}" stream. Registered Inline (like the GameState
// snapshot), so a finished game is in the history as soon as the winning pass commits, with no async
// daemon to run. Streams stored before this projection existed are back-filled by a rebuild
// (`dotnet run --project src/WebApp -- projections rebuild`), which replays them through Evolve.
public class GameSummaryProjection : SingleStreamProjection<GameSummary, string>
{
  public override GameSummary? Evolve(GameSummary? snapshot, string id, IEvent e) =>
    GameSummary.Next(snapshot, e.Data, e.Timestamp);
}
