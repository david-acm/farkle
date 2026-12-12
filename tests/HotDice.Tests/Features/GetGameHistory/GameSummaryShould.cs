using FluentAssertions;
using HotDice.Domain.GameAggregate;
using HotDice.Features.GetGameHistory;
using HotDice.SharedKernel.Turns;
using static HotDice.Domain.GameAggregate.GameEvents;

namespace HotDice.Tests.Features.GetGameHistory;

// #391 — the GameSummary read model is a fold of the "game-{code}" stream plus the event timestamps.
// It reuses GameState's own fold, so "finished" means "the game reached GameStage.Finished" by
// whatever event got it there — not a second, hand-maintained list of terminal events.
public class GameSummaryShould
{
  private static readonly DateTimeOffset T0 = new(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);

  private static GameSummary Replay(params object[] events) =>
    events.Select((e, i) => (e, at: T0.AddMinutes(i)))
      .Aggregate((GameSummary?)null, (s, x) => GameSummary.Next(s, x.e, x.at))!;

  private static readonly object[] TwoPlayersInPlay =
  [
    new V1.GameStarted(4242),
    new V2.PlayerJoined(1, "Alice", PlayerColors.For(1)),
    new V2.PlayerJoined(2, "Bob", PlayerColors.For(2)),
    new V1.GamePlayStarted(1),
  ];

  private static object[] WonByAlice() =>
  [
    .. TwoPlayersInPlay,
    new V2.DiceRolled(1, [1, 1, 1, 5, 5, 2], new Score(0), GameStage.Keeping),
    new V1.TurnPassed(1, [new Player(2, "Bob"), new Player(1, "Alice")], 1200),
    new V2.DiceRolled(2, [5, 2, 3, 4, 6, 2], new Score(0), GameStage.Keeping),
    new V1.TurnPassed(2, [new Player(1, "Alice"), new Player(2, "Bob")], 300),
    new V2.DiceRolled(1, [1, 1, 1, 1, 2, 3], new Score(0), GameStage.Keeping),
    new V1.TurnPassed(1, [new Player(2, "Bob"), new Player(1, "Alice")], 5200),
    new V1.GameWon(1, 5200),
  ];

  [Fact]
  public void StartFromTheGameStartedEvent()
  {
    var summary = Replay(new V1.GameStarted(4242));

    summary.Id.Should().Be("game-4242");
    summary.Code.Should().Be(4242);
    summary.StartedAt.Should().Be(T0);
    summary.IsFinished.Should().BeFalse();
    summary.FinishedAt.Should().BeNull();
  }

  [Fact]
  public void StayUnfinishedWhileTheGameIsInPlay()
  {
    var summary = Replay(TwoPlayersInPlay);

    summary.IsFinished.Should().BeFalse();
    summary.FinishedAt.Should().BeNull();
    summary.Game.Players.Select(p => p.Name).Should().Equal("Alice", "Bob");
  }

  [Fact]
  public void CaptureTheFinalScoreboardWinnerAndFinishTimeWhenTheGameIsWon()
  {
    var events = WonByAlice();

    var summary = Replay(events);

    summary.IsFinished.Should().BeTrue();
    summary.FinishedAt.Should().Be(T0.AddMinutes(events.Length - 1));
    summary.StartedAt.Should().Be(T0);
    summary.Game.Winner!.Name.Should().Be("Alice");
    summary.Game.ScoreTable.Should().Equal(new Dictionary<int, int> { [1] = 5200, [2] = 300 });
  }

  [Fact]
  public void KeepTheFirstFinishTimeWhenLaterEventsArrive()
  {
    var events = WonByAlice();
    var finishedAt = T0.AddMinutes(events.Length - 1);

    // A late rejected command is still appended as an inert error fact.
    var summary = Replay([.. events, new V1.PlayedOutOfTurn(2, 1)]);

    summary.FinishedAt.Should().Be(finishedAt);
    summary.IsFinished.Should().BeTrue();
  }

  [Fact]
  public void IndexPlayerNamesCaseInsensitivelyForTheHistoryFilter()
  {
    var summary = Replay(
      new V1.GameStarted(7),
      new V2.PlayerJoined(1, "Alice", PlayerColors.For(1)),
      new V1.PlayerJoined(2, "BOB"),
      new V2.PlayerJoined(3, " Cy ", PlayerColors.For(3)));

    summary.PlayerNames.Should().Equal("alice", "bob", "cy");
  }

  [Fact]
  public void IgnoreErrorEventsLikeTheGameStateFoldDoes()
  {
    var summary = Replay([.. TwoPlayersInPlay, new V1.RolledTwice(1)]);

    summary.Game.Should().BeEquivalentTo(Replay(TwoPlayersInPlay).Game);
  }
}
