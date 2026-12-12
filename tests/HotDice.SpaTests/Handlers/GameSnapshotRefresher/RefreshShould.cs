using FluentAssertions;
using Moq;
using HotDice.Ui.Features;
using static HotDice.Contracts.HttpResponses;
using Refresher = HotDice.Ui.Services.GameSnapshotRefresher;

namespace HotDice.SpaTests.Handlers.GameSnapshotRefresher;

// #419 — the refresh GameSessionLifecycle asks for after a resume or an automatic reconnect goes
// through RestoreGameState (serialized, applied only if newer — #422), for the player in the store.
public class RefreshShould : HandlerTestContext
{
  private static readonly GameStateResponse Snapshot = new(
    GameId: 42, Stage: "Rolling", CurrentPlayerId: 7, HostPlayerId: 7, TurnScore: 0,
    Scoreboard: [new PlayerScore(7, "Alice", 0)], Winner: null,
    TableCenter: [], DiceKept: [], DiceSetAside: [], Version: 3);

  public RefreshShould() =>
    Mock.Get(GameService).Setup(s => s.GetGameStateAsync(It.IsAny<int>())).ReturnsAsync(Snapshot);

  private Refresher CreateRefresher() => new(Sender, Store);

  private async Task JoinAsAlice()
  {
    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 7, PlayerName: "Alice"));
    Mock.Get(GameService).Invocations.Clear();
  }

  [Fact]
  public async Task RestoreTheJoinedPlayersGame()
  {
    await JoinAsAlice();

    await CreateRefresher().RefreshAsync(42);

    Mock.Get(GameService).Verify(s => s.GetGameStateAsync(42), Times.Once());
    State.PlayerId.Value.Should().Be(7);
    State.PlayerName.Value.Should().Be("Alice");
  }

  [Fact]
  public async Task RunThroughTheDispatchThePageSet()
  {
    await JoinAsAlice();
    var dispatched = 0;
    var refresher  = CreateRefresher();
    refresher.Dispatch = work => { dispatched++; return work(); };

    await refresher.RefreshAsync(42);

    dispatched.Should().Be(1);
    Mock.Get(GameService).Verify(s => s.GetGameStateAsync(42), Times.Once());
  }

  [Fact]
  public async Task DoNothing_BeforeThePlayerHasJoined()
  {
    await CreateRefresher().RefreshAsync(42);

    Mock.Get(GameService).Verify(s => s.GetGameStateAsync(It.IsAny<int>()), Times.Never());
  }

  [Fact]
  public async Task DoNothing_ForAGameThePlayerHasLeft()
  {
    await JoinAsAlice();

    await CreateRefresher().RefreshAsync(41);

    Mock.Get(GameService).Verify(s => s.GetGameStateAsync(It.IsAny<int>()), Times.Never());
  }
}
