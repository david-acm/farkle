using Ardalis.Result;
using Blazor.Dice;
using FluentAssertions;
using Moq;
using HotDice.Ui.Features;
using HotDice.Ui.Pages.Game.Components;
using HotDice.Ui.Services;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.SpaTests.Handlers.KeepAfterKeep;

// #409 — after a keep, the leftover dice of the same roll stay keepable until the next roll; the
// client gates Keep through the same shared TurnActionPolicy rule as the server.
public class HandleShould : HandlerTestContext
{
  private async Task JoinAsMyTurn()
  {
    Mock.Get(GameService)
      .Setup(s => s.JoinPlayerAsync(It.IsAny<int>(), It.IsAny<string>()))
      .ReturnsAsync(new JoinPlayerResponse(Id: 1, CurrentPlayerId: 1));
    await Sender.Send(new GameState.JoinPlayer.Action(new PlayerName("Alice")));
  }

  private async Task RollThenKeepTheFirstDie(params DieValue[] roll)
  {
    Mock.Get(GameService)
      .Setup(s => s.RollDiceAsync(It.IsAny<int>(), It.IsAny<int>()))
      .ReturnsAsync(Result<IList<DieValue>>.Success(roll.ToList()));
    Mock.Get(GameService)
      .Setup(s => s.KeepDiceAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<IEnumerable<int>>()))
      .ReturnsAsync(new KeepDiceResponse(0, 100));

    await Sender.Send(new GameState.RollDice.Action());
    await Sender.Send(new GameState.SetDiceAside.Action(State.DiceInPlay[0], Selected: true));
    await Sender.Send(new GameState.KeepDice.Action());
  }

  [Fact]
  public async Task EnableKeep_ForALeftoverScoringSelectionAfterAKeep()
  {
    await JoinAsMyTurn();
    await RollThenKeepTheFirstDie(DieValue.One, DieValue.Five, DieValue.Three);

    await Sender.Send(new GameState.SetDiceAside.Action(
      State.DiceInPlay.Single(d => d.Value == DieValue.Five), Selected: true));

    State.CanKeep.Should().BeTrue("the 5 is a leftover of the same roll and scores");
    State.CanRoll.Should().BeTrue();
    State.CanPass.Should().BeTrue();
  }

  [Fact]
  public async Task KeepKeepDisabled_ForANonScoringLeftoverSelection()
  {
    await JoinAsMyTurn();
    await RollThenKeepTheFirstDie(DieValue.One, DieValue.Five, DieValue.Three);

    await Sender.Send(new GameState.SetDiceAside.Action(
      State.DiceInPlay.Single(d => d.Value == DieValue.Three), Selected: true));

    State.CanKeep.Should().BeFalse("a 3 alone does not score");
  }

  [Fact]
  public async Task NotLetThePlayerSelectAtTurnStart()
  {
    await JoinAsMyTurn();

    State.CanSelectDice.Should().BeFalse("nothing has been rolled this turn");
  }

  [Fact]
  public async Task NotLetThePlayerSelectAfterAPass()
  {
    await JoinAsMyTurn();
    await RollThenKeepTheFirstDie(DieValue.One, DieValue.Five, DieValue.Three);
    Mock.Get(GameService)
      .Setup(s => s.PassTurnAsync(It.IsAny<int>(), It.IsAny<int>()))
      .ReturnsAsync(new PassTurnResponse(GameId: 0, PlayerId: 1, NewScore: 100, Winner: null, CurrentPlayerId: 1));

    await Sender.Send(new GameState.PassTurn.Action());

    State.CanSelectDice.Should().BeFalse("a fresh turn has rolled nothing");
  }

  [Fact]
  public async Task LetThePlayerSelectAfterRollingAndAfterAPartialKeep()
  {
    await JoinAsMyTurn();
    Mock.Get(GameService)
      .Setup(s => s.RollDiceAsync(It.IsAny<int>(), It.IsAny<int>()))
      .ReturnsAsync(Result<IList<DieValue>>.Success(new List<DieValue> { DieValue.One, DieValue.Five }));
    await Sender.Send(new GameState.RollDice.Action());
    State.CanSelectDice.Should().BeTrue("the roll is the player's to select from");

    await RollThenKeepTheFirstDie(DieValue.One, DieValue.Five);
    State.CanSelectDice.Should().BeTrue("the 5 is still keepable");
  }

  [Fact]
  public async Task NotLetThePlayerSelectAfterKeepingEveryDie()
  {
    await JoinAsMyTurn();
    Mock.Get(GameService)
      .Setup(s => s.RollDiceAsync(It.IsAny<int>(), It.IsAny<int>()))
      .ReturnsAsync(Result<IList<DieValue>>.Success(Enumerable.Repeat(DieValue.One, 6).ToList()));
    Mock.Get(GameService)
      .Setup(s => s.KeepDiceAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<IEnumerable<int>>()))
      .ReturnsAsync(new KeepDiceResponse(0, 2000));
    await Sender.Send(new GameState.RollDice.Action());
    foreach (var die in State.DiceInPlay.ToList())
      await Sender.Send(new GameState.SetDiceAside.Action(die, Selected: true));

    await Sender.Send(new GameState.KeepDice.Action());

    State.CanSelectDice.Should().BeFalse("hot dice: the whole roll is kept, roll again first");
  }

  private static GameStateResponse Snapshot(string stage, int[] tableCenter, int[] diceKept, int turnScore) =>
    new(
      GameId:          42,
      Stage:           stage,
      CurrentPlayerId: 1,
      HostPlayerId:    1,
      TurnScore:       turnScore,
      Scoreboard:      [new PlayerScore(1, "Alice", 0)],
      Winner:          null,
      TableCenter:     tableCenter,
      DiceKept:        diceKept,
      DiceSetAside:    []);

  [Fact]
  public async Task RestoreKeepability_AfterARefreshBetweenTwoKeeps()
  {
    Mock.Get(GameService)
      .Setup(s => s.GetGameStateAsync(It.IsAny<int>()))
      .ReturnsAsync(Snapshot("Rolling", [6, 3, 5, 6], [1, 1], turnScore: 200));

    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 1, PlayerName: "Alice"));
    await Sender.Send(new GameState.SetDiceAside.Action(
      State.DiceInPlay.Single(d => d.Value == DieValue.Five), Selected: true));

    State.CanSelectDice.Should().BeTrue();
    State.CanKeep.Should().BeTrue("game 848407: the leftover 5 can still be kept");
  }

  [Fact]
  public async Task RestoreNoKeepability_AfterARefreshFollowingHotDice()
  {
    Mock.Get(GameService)
      .Setup(s => s.GetGameStateAsync(It.IsAny<int>()))
      .ReturnsAsync(Snapshot("Rolling", [1, 1, 1, 5, 5, 5], [1, 1, 1, 5, 5, 5], turnScore: 1500));

    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 1, PlayerName: "Alice"));

    State.CanSelectDice.Should().BeFalse("the table only echoes the dice already kept");
  }

  [Fact]
  public async Task RestoreNoKeepability_AtTurnStart()
  {
    Mock.Get(GameService)
      .Setup(s => s.GetGameStateAsync(It.IsAny<int>()))
      .ReturnsAsync(Snapshot("Rolling", [1, 1, 1, 5, 5, 2], [], turnScore: 0));

    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 1, PlayerName: "Alice"));

    State.CanSelectDice.Should().BeFalse("the dice on the table are the previous player's");
  }
}
