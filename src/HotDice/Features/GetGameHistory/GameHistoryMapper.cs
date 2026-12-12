using static HotDice.Contracts.HttpResponses;

namespace HotDice.Features.GetGameHistory;

internal static class GameHistoryMapper
{
  public static GameHistoryEntry ToEntry(GameSummary summary)
  {
    var game = summary.Game;
    var players = game.Players
      .Select(p => new PlayerScore(p.Id, p.Name, game.ScoreTable.GetValueOrDefault(p.Id, 0), p.Color))
      .OrderByDescending(p => p.Score)
      .ThenBy(p => p.PlayerId)
      .ToArray();

    return new GameHistoryEntry(
      GameId: summary.Code,
      StartedAt: summary.StartedAt,
      FinishedAt: summary.FinishedAt ?? summary.StartedAt,
      Players: players,
      WinnerPlayerId: game.Winner?.Id,
      TopScore: players.Length == 0 ? 0 : players[0].Score);
  }
}
