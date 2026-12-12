using HotDice.Domain.GameAggregate;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine.Http;
using Wolverine.Marten;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.Features.AbandonGame;

// AbandonGame slice endpoint (#392). A player leaves a game in play; the others carry on (or the
// last opponent wins), and the departure is broadcast so every remaining screen updates. Both ids
// come from the route, so there is no request body.
public static class AbandonGameEndpoint
{
  public static string StreamId(int gameId) => $"game-{gameId}";

  [WolverinePost("/api/games/{gameId:int}/players/{playerId:int}/abandon")]
  public static (Results<Ok<PlayerAbandonedResponse>, ProblemHttpResult>, Events, GameNotifications.PlayerAbandoned?, GameNotifications.CommandRejected?) Post(
    int gameId, int playerId,
    [WriteAggregate(FromMethod = nameof(StreamId))] GameState state) =>
    SliceOutcome.From(
      state,
      AbandonGameDecider.Decide(new AbandonGameCommand(gameId, playerId), state),
      s => AbandonGameMapper.ToPlayerAbandonedResponse(s, playerId),
      new GameNotifications.PlayerAbandoned(gameId, playerId));
}
