using HotDice.SharedKernel.Turns;
using FluentAssertions;

namespace HotDice.Tests.Turns;

// Direct unit tests for the shared, infra-free turn-action policy — the single source of
// truth for "which of Roll / Keep / Pass is valid at this stage", reused by the domain
// validators (SingleRoll / PlayerCanPass) and the client's button gating.
public class TurnActionPolicyShould
{
  [Theory]
  // stage,             hasActed, selectionScores, CanRoll, CanKeep, CanPass
  // Turn start — can only roll; no keep (nothing rolled), no pass (haven't acted).
  [InlineData(GameStage.Rolling,  false, false, true,  false, false)]
  // After a roll — no second roll; keep only if the selection scores; pass now allowed.
  [InlineData(GameStage.Keeping,  true,  true,  false, true,  true)]
  // After a roll with a non-scoring selection (a "farkle" in progress) — keep is disabled.
  [InlineData(GameStage.Keeping,  true,  false, false, false, true)]
  // After a keep, back to rolling — can roll again OR pass (already acted this turn).
  [InlineData(GameStage.Rolling,  true,  false, true,  false, true)]
  // Finished — nothing is valid, whatever the other inputs.
  [InlineData(GameStage.Finished, true,  true,  false, false, false)]
  [InlineData(GameStage.Finished, false, false, false, false, false)]
  public void GateEachActionByStage(
    GameStage stage, bool hasActed, bool selectionScores,
    bool canRoll, bool canKeep, bool canPass)
  {
    var availability = TurnActionPolicy.Evaluate(stage, hasActed, selectionScores);

    availability.Should().Be(new ActionAvailability(canRoll, canKeep, canPass));
  }
}

// #409 — after a keep the player may keep more scoring dice from the same roll until they roll
// again; nothing is keepable at turn start or after a keep that used every die (hot dice).
public class TurnActionPolicyKeepAfterKeepShould
{
  [Theory]
  // stage,            hasActed, selectionScores, diceKept, CanRoll, CanKeep, CanPass
  // After keeping two of six dice, a scoring leftover selection can be kept.
  [InlineData(GameStage.Rolling, true,  true,  2, true, true,  true)]
  // …but not a non-scoring one.
  [InlineData(GameStage.Rolling, true,  false, 2, true, false, true)]
  // After a hot-dice keep (every die kept) there is nothing left of the roll to keep.
  [InlineData(GameStage.Rolling, true,  true,  6, true, false, true)]
  [InlineData(GameStage.Rolling, true,  true,  12, true, false, true)]
  // Turn start: the table holds the previous player's dice, which are not yours.
  [InlineData(GameStage.Rolling, false, true,  0, true, false, false)]
  // Keeping is unchanged: the selection alone decides.
  [InlineData(GameStage.Keeping, true,  true,  6, false, true, true)]
  public void LetAPlayerKeepMoreDiceFromTheSameRoll(
    GameStage stage, bool hasActed, bool selectionScores, int diceKept,
    bool canRoll, bool canKeep, bool canPass)
  {
    var availability = TurnActionPolicy.Evaluate(stage, hasActed, selectionScores, diceKept);

    availability.Should().Be(new ActionAvailability(canRoll, canKeep, canPass));
  }

  [Theory]
  [InlineData(GameStage.Keeping,           true,  0, true)]
  [InlineData(GameStage.Keeping,           true,  6, true)]
  [InlineData(GameStage.Rolling,           true,  2, true)]
  [InlineData(GameStage.Rolling,           true,  8, true)]
  [InlineData(GameStage.Rolling,           true,  6, false)]
  [InlineData(GameStage.Rolling,           false, 0, false)]
  [InlineData(GameStage.Finished,          true,  2, false)]
  [InlineData(GameStage.WaitingForPlayers, false, 0, false)]
  public void SayWhetherTheDiceOnTheTableAreTheCurrentPlayersToSelect(
    GameStage stage, bool hasActed, int diceKept, bool canSelect)
  {
    TurnActionPolicy.CanSelectDice(stage, hasActed, diceKept).Should().Be(canSelect);
  }
}
