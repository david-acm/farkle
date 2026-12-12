using FluentAssertions;
using Moq;
using HotDice.Ui.Features;
using HotDice.Ui.Pages.Game.Components;
using HotDice.Ui.Services;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.SpaTests.Handlers.AbandonGame;

// #392 — covers Features/Actions/AbandonGame.cs (the local player leaves) and
// Features/Actions/RemotePlayerAbandoned.cs (someone else left, pushed over SignalR).
public class HandleShould : HandlerTestContext
{
  private const int Game = 123_456;

  // Joins the store into game 123456 as `me`, with Alice (1), Bob (2) and Cara (3) at the table.
  private async Task JoinAsync(int me, int currentPlayerId = 1)
  {
    LobbyPlayer[] roster = [new(1, "Alice", "#111111"), new(2, "Bob", "#222222"), new(3, "Cara", "#333333")];
    Mock.Get(GameService)
      .Setup(s => s.JoinPlayerAsync(It.IsAny<int>(), It.IsAny<string>()))
      .ReturnsAsync(new JoinPlayerResponse(me, currentPlayerId, 1, "Rolling", roster));

    await Sender.Send(new GameState.SetGameId.Action(new GameId(Game)));
    await Sender.Send(new GameState.JoinPlayer.Action(new PlayerName(roster[me - 1].Name)));
  }

  private static PlayerAbandonedResponse BobLeft(int currentPlayerId, WinnerResponse? winner = null, int gameId = Game) =>
    new(
      GameId:          gameId,
      PlayerId:        2,
      PlayerName:      "Bob",
      Stage:           winner is null ? "Rolling" : "Finished",
      CurrentPlayerId: currentPlayerId,
      Scoreboard:      [new PlayerScore(1, "Alice", 300, "#111111"), new PlayerScore(3, "Cara", 50, "#333333")],
      Winner:          winner,
      TurnNumber:      4);

  [Fact]
  public async Task AbandonGame_TellsTheServerWhoIsLeaving_ThenResetsTheStore()
  {
    await JoinAsync(me: 2);

    await Sender.Send(new GameState.AbandonGame.Action());

    Mock.Get(GameService).Verify(s => s.AbandonGameAsync(Game, 2), Times.Once);
    State.HasJoined.Should().BeFalse("the player is no longer part of the game");
    State.GameId.Value.Should().Be(0);
    State.PlayerId.Value.Should().Be(0);
    State.Scoreboard.Should().BeEmpty();
  }

  [Fact]
  public async Task AbandonGame_KeepsThePlayerInTheGame_WhenTheServerCallFails()
  {
    await JoinAsync(me: 2);
    Mock.Get(GameService)
      .Setup(s => s.AbandonGameAsync(It.IsAny<int>(), It.IsAny<int>()))
      .ThrowsAsync(new HttpRequestException("offline"));

    // BlazorState's pipeline does not rethrow a failing handler: it rolls the store back to the
    // pre-action state. "Still joined" is therefore how a caller tells the abandon did not happen.
    await Sender.Send(new GameState.AbandonGame.Action());

    State.HasJoined.Should().BeTrue("nothing was abandoned, so the player is still seated");
    State.GameId.Value.Should().Be(Game);
    State.Scoreboard.Should().HaveCount(3);
  }

  [Fact]
  public async Task RemotePlayerAbandoned_DropsTheDepartedPlayerFromTheScoreboard()
  {
    await JoinAsync(me: 1);

    await Sender.Send(new GameState.RemotePlayerAbandoned.Action(BobLeft(currentPlayerId: 1)));

    State.Scoreboard.Select(p => p.Name).Should().Equal("Alice", "Cara");
    State.Scoreboard.Single(p => p.Name == "Alice").Score.Should().Be(300);
    State.Scoreboard.Single(p => p.Name == "Cara").Color.Should().Be("#333333");
    State.TurnNumber.Should().Be(4);
    State.WinnerName.Should().BeNull();
  }

  [Fact]
  public async Task RemotePlayerAbandoned_LeavesMyTurnInFlightAlone_WhenAWaitingPlayerLeft()
  {
    await JoinAsync(me: 1, currentPlayerId: 1);
    State.DiceInPlay.Add(DiceInfo.Unselected(0, DieValue.Five));
    State.PlayStage        = HotDice.SharedKernel.Turns.GameStage.Keeping;
    State.HasActedThisTurn = true;

    await Sender.Send(new GameState.RemotePlayerAbandoned.Action(BobLeft(currentPlayerId: 1)));

    State.CurrentPlayerId.Should().Be(1);
    State.DiceInPlay.Should().ContainSingle("my roll is still on the table");
    State.PlayStage.Should().Be(HotDice.SharedKernel.Turns.GameStage.Keeping);
    State.HasActedThisTurn.Should().BeTrue();
  }

  [Fact]
  public async Task RemotePlayerAbandoned_StartsAFreshTurn_WhenTheInTurnPlayerLeft()
  {
    // Bob (2) was in turn and I (Cara, 3) had been watching his dice.
    await JoinAsync(me: 3, currentPlayerId: 2);
    State.DiceInPlay.Add(DiceInfo.Unselected(0, DieValue.Five));
    State.PlayStage        = HotDice.SharedKernel.Turns.GameStage.Keeping;
    State.HasActedThisTurn = true;

    await Sender.Send(new GameState.RemotePlayerAbandoned.Action(BobLeft(currentPlayerId: 3)));

    State.CurrentPlayerId.Should().Be(3);
    State.IsMyTurn.Should().BeTrue();
    State.DiceInPlay.Should().BeEmpty("the departed player's dice are cleared");
    State.TurnScore.Value.Should().Be(0);
    State.CanRoll.Should().BeTrue("the turn passed to me and starts awaiting a roll");
    State.CanPass.Should().BeFalse();
  }

  // #409 — the fresh turn also forgets the dice kept so far, so a later keep is not mistaken for
  // hot dice by the shared keepability rule.
  [Fact]
  public async Task RemotePlayerAbandoned_ForgetsTheDiceKeptThisTurn_WhenTheInTurnPlayerLeft()
  {
    await JoinAsync(me: 3, currentPlayerId: 2);
    State.PlayStage        = HotDice.SharedKernel.Turns.GameStage.Rolling;
    State.HasActedThisTurn = true;
    State.DiceKeptThisTurn = 2;

    await Sender.Send(new GameState.RemotePlayerAbandoned.Action(BobLeft(currentPlayerId: 3)));

    State.DiceKeptThisTurn.Should().Be(0);
    State.CanSelectDice.Should().BeFalse("nothing has been rolled in the fresh turn");
  }

  [Fact]
  public async Task RemotePlayerAbandoned_SurfacesTheWinner_WhenTheLastOpponentLeft()
  {
    await JoinAsync(me: 1);

    await Sender.Send(new GameState.RemotePlayerAbandoned.Action(
      BobLeft(currentPlayerId: 1, winner: new WinnerResponse(1, "Alice", 300))));

    State.WinnerName.Should().Be("Alice");
    State.IsGameOver.Should().BeTrue();
  }

  [Fact]
  public async Task RemotePlayerAbandoned_IgnoresAPushForAGameThisClientIsNotIn()
  {
    await JoinAsync(me: 1);

    await Sender.Send(new GameState.RemotePlayerAbandoned.Action(BobLeft(currentPlayerId: 3, gameId: 999_999)));

    State.Scoreboard.Should().HaveCount(3);
    State.CurrentPlayerId.Should().Be(1);
  }

  [Fact]
  public async Task RemotePlayerAbandoned_IgnoresTheEchoOfMyOwnDeparture()
  {
    // The leaver's hub connection can still receive the broadcast of their own departure after the
    // store was reset — it must not repopulate a game they already left.
    await JoinAsync(me: 2);
    await Sender.Send(new GameState.AbandonGame.Action());

    await Sender.Send(new GameState.RemotePlayerAbandoned.Action(BobLeft(currentPlayerId: 1, gameId: 0)));

    State.Scoreboard.Should().BeEmpty();
    State.CurrentPlayerId.Should().Be(0);
  }
}
