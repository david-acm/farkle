using FluentAssertions;
using Xunit;

namespace HotDice.DeviceTests;

/// <summary>
/// The device happy path keeps a scoring die. Against a local gate backend the dice are scripted,
/// but against a DEPLOYED backend (#345) they are random, and die faces are not in the DOM — so the
/// test reads the roll from the backend and picks which tray slots to tap. These pin that choice.
/// Device-free: they run in the gate's preflight, no emulator needed.
/// </summary>
public sealed class ScoringPickShould
{
    [Fact]
    public void PickTheFirstOne() =>
        ScoringPick.Choose([2, 5, 1, 4, 1, 6]).Should().Equal(2);

    [Fact]
    public void PickTheFirstFiveWhenThereIsNoOne() =>
        ScoringPick.Choose([2, 3, 6, 5, 4, 5]).Should().Equal(3);

    [Fact]
    public void PickSlotZeroForTheScriptedAllOnesRoll() =>
        ScoringPick.Choose([1, 1, 1, 1, 1, 1]).Should().Equal(0);

    [Fact]
    public void PickAThreeOfAKindWhenThereIsNoOneOrFive() =>
        ScoringPick.Choose([4, 6, 4, 3, 4, 2]).Should().Equal(0, 2, 4);

    [Fact]
    public void PickOnlyThreeDiceOfALargerSet() =>
        ScoringPick.Choose([6, 6, 2, 6, 6, 3]).Should().Equal(0, 1, 3);

    [Fact]
    public void PickNothingWhenNoDieScoresOnItsOwn() =>
        ScoringPick.Choose([2, 3, 4, 6, 3, 2]).Should().BeEmpty();

    [Fact]
    public void PickNothingFromAnEmptyTable() =>
        ScoringPick.Choose([]).Should().BeEmpty();
}
