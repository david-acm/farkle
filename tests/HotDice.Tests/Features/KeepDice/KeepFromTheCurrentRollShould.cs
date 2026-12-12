using System.Collections.Immutable;
using HotDice.Domain.GameAggregate;
using HotDice.Features.KeepDice;
using HotDice.Features.SetDiceAside;
using HotDice.SharedKernel.Turns;
using FluentAssertions;
using static HotDice.Domain.GameAggregate.GameEvents;

namespace HotDice.Tests.Features.KeepDice;

// #409 — until the player rolls again they may keep more scoring dice from the same roll, and
// only dice of the current turn's latest, not-yet-kept roll can be set aside or kept.
public class KeepFromTheCurrentRollShould
{
  private const int Game = 848407;

  private static GameState Fold(GameState state, IEnumerable<object> events) =>
    GameState.Fold(state, events);

  // Production game 848407: the player rolled 1 1 6 3 5 6 and kept the two 1s.
  private static GameState AfterKeepingTwoOnes()
  {
    var rolled = GameState.Fold(
      new V1.GameStarted(Game),
      new V2.PlayerJoined(1, "David", PlayerColors.For(1)),
      new V1.GamePlayStarted(1),
      new V2.DiceRolled(1, new[] { 1, 1, 6, 3, 5, 6 }, new Score(0), GameStage.Keeping));

    return Fold(rolled,
      KeepDiceDecider.Decide(new KeepDiceCommand(Game, 1, [DieValue.One, DieValue.One]), rolled));
  }

  // Two players; player 1 rolled 1 1 1 5 5 2, kept one 5 and passed, so player 2's turn starts with
  // player 1's dice still on the table.
  private static GameState PlayerTwoAtTurnStart() => GameState.Fold(
    new V1.GameStarted(1),
    new V2.PlayerJoined(1, "Alice", PlayerColors.For(1)),
    new V2.PlayerJoined(2, "Bob", PlayerColors.For(2)),
    new V1.GamePlayStarted(1),
    new V2.DiceRolled(1, new[] { 1, 1, 1, 5, 5, 2 }, new Score(0), GameStage.Keeping),
    new V1.DiceKept(1, new[] { 5 }, new[] { 1, 1, 1, 5, 2 }, 50),
    new V1.TurnPassed(1,
      ImmutableArray.Create(new Player(2, "Bob"), new Player(1, "Alice")), 50));

  // Player 1 kept all six dice of the roll (hot dice); the table echoes the full set.
  private static GameState AfterHotDice() => GameState.Fold(
    new V1.GameStarted(1),
    new V2.PlayerJoined(1, "Alice", PlayerColors.For(1)),
    new V1.GamePlayStarted(1),
    new V2.DiceRolled(1, new[] { 1, 1, 1, 5, 5, 5 }, new Score(0), GameStage.Keeping),
    new V1.DiceKept(1, new[] { 1, 1, 1, 5, 5, 5 }, new[] { 1, 1, 1, 5, 5, 5 }, 1500));

  // Player 1 rolled nothing that scores.
  private static GameState AfterFarkle() => GameState.Fold(
    new V1.GameStarted(1),
    new V2.PlayerJoined(1, "Alice", PlayerColors.For(1)),
    new V1.GamePlayStarted(1),
    new V2.DiceRolled(1, new[] { 2, 3, 4, 6, 2, 3 }, new Score(0), GameStage.Keeping));

  [Fact]
  public void SetAsideALeftoverScoringDieAfterAKeep()
  {
    var events = SetDiceAsideDecider.Decide(
      new SetDiceAsideCommand(Game, 1, DieValue.Five), AfterKeepingTwoOnes());

    events.Should().ContainSingle().Which.Should().Be(new V1.DiceSetAside(1, 5));
  }

  [Fact]
  public void KeepALeftoverScoringDieFromTheSameRoll()
  {
    var kept    = AfterKeepingTwoOnes();
    var setAside = Fold(kept,
      SetDiceAsideDecider.Decide(new SetDiceAsideCommand(Game, 1, DieValue.Five), kept));

    var events = KeepDiceDecider.Decide(
      new KeepDiceCommand(Game, 1, [DieValue.Five]), setAside).ToList();

    events.Should().ContainSingle().Which.Should().BeEquivalentTo(
      new V1.DiceKept(1, new[] { 5 }, new[] { 6, 3, 6 }, 250));
    var after = Fold(setAside, events);
    after.TurnScore.Value.Should().Be(250);
    after.DiceToRoll.Should().Be(3, "three of the six dice are kept this turn");
  }

  [Fact]
  public void RejectKeepingThePreviousPlayersDiceAtTurnStart()
  {
    var events = KeepDiceDecider.Decide(
      new KeepDiceCommand(1, 2, [DieValue.One, DieValue.One, DieValue.One]), PlayerTwoAtTurnStart());

    events.Should().ContainSingle().Which.Should().BeOfType<DiceNotAllowedToBeKept>();
  }

  [Fact]
  public void RejectSettingAsideThePreviousPlayersDiceAtTurnStart()
  {
    var events = SetDiceAsideDecider.Decide(
      new SetDiceAsideCommand(1, 2, DieValue.One), PlayerTwoAtTurnStart());

    events.Should().ContainSingle()
      .Which.Should().Be(new V1.DieNotAvailableToSetAside(2, 1));
  }

  [Fact]
  public void RejectKeepingAgainAfterHotDiceBeforeRolling()
  {
    var events = KeepDiceDecider.Decide(
      new KeepDiceCommand(1, 1, [DieValue.One]), AfterHotDice());

    events.Should().ContainSingle().Which.Should().BeOfType<DiceNotAllowedToBeKept>();
  }

  [Fact]
  public void RejectSettingAsideAgainAfterHotDiceBeforeRolling()
  {
    var events = SetDiceAsideDecider.Decide(
      new SetDiceAsideCommand(1, 1, DieValue.One), AfterHotDice());

    events.Should().ContainSingle()
      .Which.Should().Be(new V1.DieNotAvailableToSetAside(1, 1));
  }

  [Fact]
  public void RejectKeepingAfterAFarkle()
  {
    var events = KeepDiceDecider.Decide(
      new KeepDiceCommand(1, 1, [DieValue.Two]), AfterFarkle());

    events.Should().ContainSingle().Which.Should().BeOfType<DiceNotAllowedToBeKept>();
  }

  [Fact]
  public void StillFoldAStoredSetAsideMadeWhileAwaitingARoll()
  {
    // Game 848407's stream as stored before the fix: a set-aside appended in the Rolling stage.
    var replayed = Fold(AfterKeepingTwoOnes(), [new V1.DiceSetAside(1, 5)]);

    replayed.GameStage.Should().Be(GameStage.Rolling);
    replayed.DiceSetAside.Should().Equal(DieValue.Five);
    replayed.TableCenter.Should().Equal(DieValue.Six, DieValue.Three, DieValue.Five, DieValue.Six);
  }
}
