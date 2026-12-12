using HotDice.Domain.GameAggregate;
using HotDice.SharedKernel.Turns;
using FluentAssertions;
using static HotDice.Domain.GameAggregate.GameEvents;

namespace HotDice.Tests.Domain;

// #392 — how GameState folds V1.PlayerAbandoned: who is left in rotation, whose turn it is, what
// happens to the departed player's score and id, and that Marten's Create/Apply replay agrees with
// the pure Fold the deciders and endpoints use.
public class PlayerAbandonedShould
{
  private static readonly object[] ThreePlayersInPlay =
  [
    new V1.GameStarted(7),
    new V2.PlayerJoined(1, "Alice", PlayerColors.For(1)),
    new V2.PlayerJoined(2, "Bob", PlayerColors.For(2)),
    new V2.PlayerJoined(3, "Cara", PlayerColors.For(3)),
    new V1.GamePlayStarted(1),
  ];

  // Alice (in turn) has rolled, set one die aside, and kept 100 — a turn fully in flight.
  private static readonly object[] AliceMidTurn =
  [
    .. ThreePlayersInPlay,
    new V2.DiceRolled(1, [1, 5, 2, 3, 4, 6], new Score(0), GameStage.Keeping),
    new V2.DiceKept(1, [1], [5, 2, 3, 4, 6], 100, GameStage.Rolling),
    new V2.DiceRolled(1, [5, 2, 3, 4, 6], new Score(100), GameStage.Keeping),
    new V1.DiceSetAside(1, 5),
  ];

  [Fact]
  public void RemoveAWaitingPlayerFromRotation_WithoutDisturbingTheTurnInFlight()
  {
    var before = GameState.Fold(AliceMidTurn);

    var after = GameState.Fold(before, [new V1.PlayerAbandoned(7, 2)]);

    after.Players.Select(p => p.Id).Should().Equal(1, 3);
    after.PlayerInTurn.Should().Be(1);
    // Alice's turn is untouched: same dice, same selection, same score, same turn ordinal.
    after.TableCenter.Should().Equal(before.TableCenter);
    after.DiceSetAside.Should().Equal(before.DiceSetAside);
    after.DiceKept.Should().Equal(before.DiceKept);
    after.TurnScore.Should().Be(before.TurnScore);
    after.GameStage.Should().Be(GameStage.Keeping);
    after.HasActedThisTurn.Should().BeTrue();
    after.TurnNumber.Should().Be(before.TurnNumber);
  }

  [Fact]
  public void HandTheTurnToTheNextPlayer_WhenTheInTurnPlayerAbandons()
  {
    var before = GameState.Fold(AliceMidTurn);

    var after = GameState.Fold(before, [new V1.PlayerAbandoned(7, 1)]);

    after.Players.Select(p => p.Id).Should().Equal(2, 3);
    after.PlayerInTurn.Should().Be(2);
    // Bob starts a clean turn: nothing of Alice's unfinished turn leaks into it.
    after.GameStage.Should().Be(GameStage.Rolling);
    after.HasActedThisTurn.Should().BeFalse();
    after.TurnScore.Value.Should().Be(0);
    after.TableCenter.Should().BeEmpty();
    after.DiceKept.Should().BeEmpty();
    after.DiceSetAside.Should().BeEmpty();
    after.StraightsKeptThisTurn.Should().Be(0);
    after.DiceToRoll.Should().Be(6);
    after.TurnNumber.Should().Be(before.TurnNumber + 1); // #244 — a new turn began
  }

  [Fact]
  public void ForfeitTheUnbankedTurnScore_WhenTheInTurnPlayerAbandons()
  {
    var after = GameState.Fold([.. AliceMidTurn, new V1.PlayerAbandoned(7, 1)]);

    after.GameScoreFor(1).Value.Should().Be(0); // the 100 in flight was never banked
  }

  [Fact]
  public void KeepTheRemainingPlayersScoresAndIds()
  {
    var before = GameState.Fold(ThreePlayersInPlay);
    before = GameState.Fold(before,
    [
      new V1.TurnPassed(1, [before.Players[1], before.Players[2], before.Players[0]], 300),
      new V1.TurnPassed(2, [before.Players[2], before.Players[0], before.Players[1]], 450),
    ]);

    var after = GameState.Fold(before, [new V1.PlayerAbandoned(7, 1)]);

    after.Players.Should().Equal(before.Players.Where(p => p.Id != 1)); // same ids, names, colours, order
    after.GameScoreFor(2).Value.Should().Be(450);
    after.GameScoreFor(3).Value.Should().Be(0);
    after.PlayerInTurn.Should().Be(3); // Cara was in turn and still is
  }

  [Fact]
  public void RememberWhoAbandonedAndWhatTheyHadBanked()
  {
    var before = GameState.Fold(ThreePlayersInPlay);
    before = GameState.Fold(before,
      [new V1.TurnPassed(1, [before.Players[1], before.Players[2], before.Players[0]], 300)]);

    var after = GameState.Fold(before, [new V1.PlayerAbandoned(7, 1)]);

    after.AbandonedPlayers.Should().ContainSingle()
      .Which.Should().Be(new Player(1, "Alice", PlayerColors.For(1)));
    after.GameScoreFor(1).Value.Should().Be(300); // history is kept; only the rotation changes
  }

  [Fact]
  public void KeepTheRotationWithoutTheDepartedPlayer_OnLaterPasses()
  {
    // Bob leaves, then Alice passes: the TurnPassed order is built from the surviving roster.
    var state = GameState.Fold([.. ThreePlayersInPlay, new V1.PlayerAbandoned(7, 2)]);
    state = GameState.Fold(state,
    [
      new V2.DiceRolled(1, [1, 2, 3, 4, 6, 6], new Score(0), GameStage.Keeping),
      new V1.TurnPassed(1, [state.Players[1], state.Players[0]], 0),
    ]);

    state.Players.Select(p => p.Id).Should().Equal(3, 1);
    state.PlayerInTurn.Should().Be(3);
  }

  [Fact]
  public void CrownTheRemainingPlayer_WhenGameWonFollowsInATwoPlayerGame()
  {
    var state = GameState.Fold(
      new V1.GameStarted(7),
      new V2.PlayerJoined(1, "Alice", PlayerColors.For(1)),
      new V2.PlayerJoined(2, "Bob", PlayerColors.For(2)),
      new V1.GamePlayStarted(1),
      new V1.PlayerAbandoned(7, 1), // the in-turn player forfeits…
      new V1.GameWon(2, 0));        // …and the decider crowns the opponent

    state.GameStage.Should().Be(GameStage.Finished);
    state.Winner.Should().Be(new Player(2, "Bob", PlayerColors.For(2)));
    state.Players.Select(p => p.Id).Should().Equal(2);
  }

  [Fact]
  public void CloseTheGameWithNoWinner_WhenTheLastPlayerAbandons()
  {
    var state = GameState.Fold(
      new V1.GameStarted(7),
      new V2.PlayerJoined(1, "Alice", PlayerColors.For(1)),
      new V1.GamePlayStarted(1),
      new V2.DiceRolled(1, [1, 5, 2, 3, 4, 6], new Score(0), GameStage.Keeping),
      new V1.PlayerAbandoned(7, 1));

    state.Players.Should().BeEmpty();
    state.GameStage.Should().Be(GameStage.Finished); // nothing can be played on an empty table
    state.Winner.Should().BeNull();
    state.TableCenter.Should().BeEmpty();
  }

  [Fact]
  public void IgnoreADepartureOfSomeoneWhoIsNotAtTheTable()
  {
    var before = GameState.Fold(ThreePlayersInPlay);

    var after = GameState.Fold(before, [new V1.PlayerAbandoned(7, 99)]);

    after.Should().BeEquivalentTo(before);
  }

  // Marten rebuilds the snapshot through the conventional Create/Apply methods; deciders, endpoints
  // and tests use the pure Fold. The two must agree event-for-event or a replayed game would differ
  // from the one the players saw.
  [Theory]
  [InlineData(1)] // the in-turn player leaves
  [InlineData(2)] // a waiting player leaves
  public void ReplayThroughMartenApplyExactlyLikeThePureFold(int abandoningPlayer)
  {
    var joined1 = new V2.PlayerJoined(1, "Alice", PlayerColors.For(1));
    var joined2 = new V2.PlayerJoined(2, "Bob", PlayerColors.For(2));
    var joined3 = new V2.PlayerJoined(3, "Cara", PlayerColors.For(3));
    var began   = new V1.GamePlayStarted(1);
    var rolled  = new V2.DiceRolled(1, [1, 5, 2, 3, 4, 6], new Score(0), GameStage.Keeping);
    var kept    = new V2.DiceKept(1, [1], [5, 2, 3, 4, 6], 100, GameStage.Rolling);
    var left    = new V1.PlayerAbandoned(7, abandoningPlayer);

    var replayed = GameState.Create(new V1.GameStarted(7))
      .Apply(joined1).Apply(joined2).Apply(joined3).Apply(began).Apply(rolled).Apply(kept)
      .Apply(left);

    // The survivors play on: whoever is now in turn rolls and passes.
    var inTurn  = replayed.Players[0];
    var roll2   = new V2.DiceRolled(inTurn.Id, [2, 2, 3, 4, 6, 6], new Score(0), GameStage.Keeping);
    var passed  = new V1.TurnPassed(inTurn.Id, replayed.Players.Remove(inTurn).Add(inTurn), 0);
    replayed = replayed.Apply(roll2).Apply(passed);

    var folded = GameState.Fold(
      new V1.GameStarted(7), joined1, joined2, joined3, began, rolled, kept, left, roll2, passed);

    replayed.Should().BeEquivalentTo(folded, o => o.WithStrictOrdering());
    replayed.Players.Select(p => p.Id).Should().NotContain(abandoningPlayer);
  }
}
