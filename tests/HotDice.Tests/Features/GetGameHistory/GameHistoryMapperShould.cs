using System.Collections.Immutable;
using FluentAssertions;
using HotDice.Domain.GameAggregate;
using HotDice.Features.GetGameHistory;
using HotDice.SharedKernel.Turns;
using static HotDice.Domain.GameAggregate.GameEvents;

namespace HotDice.Tests.Features.GetGameHistory;

// #391 — maps a finished GameSummary to the history row the client lists.
public class GameHistoryMapperShould
{
  private static readonly DateTimeOffset Start = new(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);
  private static readonly DateTimeOffset End = Start.AddMinutes(25);

  private static GameSummary Finished(Player? winner, params (int Id, string Name, int Score)[] players) =>
    new()
    {
      Id = "game-55", Code = 55, StartedAt = Start, FinishedAt = End, IsFinished = true,
      Game = new GameState
      {
        Code = 55,
        GameStage = GameStage.Finished,
        Winner = winner,
        Players = [.. players.Select(p => new Player(p.Id, p.Name, PlayerColors.For(p.Id)))],
        ScoreTable = players.ToDictionary(p => p.Id, p => p.Score)
          .ToImmutableDictionary(),
      }
    };

  [Fact]
  public void ListPlayersHighestScoreFirstWithTheTopScoreAndWinner()
  {
    var entry = GameHistoryMapper.ToEntry(
      Finished(new Player(2, "Bob"), (1, "Alice", 3100), (2, "Bob", 5050), (3, "Cy", 0)));

    entry.GameId.Should().Be(55);
    entry.StartedAt.Should().Be(Start);
    entry.FinishedAt.Should().Be(End);
    entry.Players.Select(p => p.Name).Should().Equal("Bob", "Alice", "Cy");
    entry.Players[0].Color.Should().Be(PlayerColors.For(2));
    entry.TopScore.Should().Be(5050);
    entry.WinnerPlayerId.Should().Be(2);
  }

  [Fact]
  public void LeaveTheWinnerEmptyForAGameThatFinishedWithoutOne()
  {
    var entry = GameHistoryMapper.ToEntry(Finished(winner: null, (1, "Solo", 800)));

    entry.WinnerPlayerId.Should().BeNull();
    entry.TopScore.Should().Be(800);
  }
}
