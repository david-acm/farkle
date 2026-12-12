using HotDice.Domain.GameAggregate;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.Features;

internal static class AbandonGameMapper
{
  // Builds the PlayerAbandoned payload from game state. Shared by the HTTP endpoint (response) and
  // the broadcast. `abandonedByPlayerId` is the player who left; their name comes from the state's
  // record of departed players.
  public static PlayerAbandonedResponse ToPlayerAbandonedResponse(GameState s, int abandonedByPlayerId) =>
    new(
      s.Code,
      abandonedByPlayerId,
      s.AbandonedPlayers.FirstOrDefault(p => p.Id == abandonedByPlayerId)?.Name ?? "",
      s.GameStage.ToString(),
      s.PlayerInTurn,
      s.Players.Select(p => new PlayerScore(p.Id, p.Name, s.GameScoreFor(p.Id), p.Color)).ToArray(),
      s.Winner == null
        ? null
        : new WinnerResponse(s.Winner.Id, s.Winner.Name, s.GameScoreFor(s.Winner.Id)),
      TurnNumber: s.TurnNumber,
      Version: s.Version); // #422
}
