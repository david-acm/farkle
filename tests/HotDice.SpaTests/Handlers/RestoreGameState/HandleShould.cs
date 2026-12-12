using FluentAssertions;
using Moq;
using HotDice.Ui.Features;
using HotDice.Ui.Pages.Game.Components;
using HotDice.Ui.Services;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.SpaTests.Handlers.RestoreGameState;

// Covers HotDice.Ui/Features/Actions/RestoreGameState.cs — re-hydrating the
// store from a server snapshot + the session-stored identity on refresh/reconnect.
public class HandleShould : HandlerTestContext
{
  private static GameStateResponse Snapshot(int currentPlayerId, string stage = "Keeping") =>
    new(
      GameId:          42,
      Stage:           stage,
      CurrentPlayerId: currentPlayerId,
      HostPlayerId:    1,
      TurnScore:       150,
      Scoreboard:      [new PlayerScore(1, "Host", 500), new PlayerScore(7, "Alice", 150)],
      Winner:          null,
      TableCenter:     [1, 2, 3],
      DiceKept:        [5, 5],
      DiceSetAside:    []);

  [Fact]
  public async Task RestoreIdentityScoreboardAndDice_WhenItIsMyTurn()
  {
    Mock.Get(GameService)
      .Setup(s => s.GetGameStateAsync(It.IsAny<int>()))
      .ReturnsAsync(Snapshot(currentPlayerId: 7));

    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 7, PlayerName: "Alice"));

    State.GameId.Value.Should().Be(42);
    State.PlayerId.Value.Should().Be(7);
    State.PlayerName.Value.Should().Be("Alice");
    State.CurrentPlayerId.Should().Be(7);
    State.IsMyTurn.Should().BeTrue();
    State.GameStage.Should().Be("Keeping");
    State.HostPlayerId.Should().Be(1);
    State.WinnerName.Should().BeNull();

    State.Scoreboard.Should().HaveCount(2);
    State.Scoreboard.Single(s => s.Name == "Alice").Score.Should().Be(150);
    State.Roster.Should().HaveCount(2);

    // The active player's turn resumes: their dice are back on the table.
    State.TurnScore.Value.Should().Be(150);
    State.DiceInPlay.Should().HaveCount(3);
    State.DiceInPlay.Select(d => d.Value).Should().Equal(DieValue.One, DieValue.Two, DieValue.Three);
    State.DiceInPlay.Should().OnlyContain(d => !d.IsSelected);
    State.DiceInPlay.Select(d => d.Index).Should().Equal(0, 1, 2);
  }

  [Fact]
  public async Task RestoreBoardButNotDice_WhenItIsAnotherPlayersTurn()
  {
    Mock.Get(GameService)
      .Setup(s => s.GetGameStateAsync(It.IsAny<int>()))
      .ReturnsAsync(Snapshot(currentPlayerId: 7));

    // Restoring as the host (player 1), but it is Alice's (player 7) turn.
    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 1, PlayerName: "Host"));

    State.PlayerId.Value.Should().Be(1);
    State.CurrentPlayerId.Should().Be(7);
    State.IsMyTurn.Should().BeFalse();
    State.GameStage.Should().Be("Keeping");
    State.Scoreboard.Should().HaveCount(2);

    // Non-active players never see the active player's dice in live play, so a refresh
    // must not surface them either.
    State.DiceInPlay.Should().BeEmpty();
    State.TurnScore.Value.Should().Be(0);
  }

  [Fact]
  public async Task SurfaceWinner_WhenGameIsOver()
  {
    Mock.Get(GameService)
      .Setup(s => s.GetGameStateAsync(It.IsAny<int>()))
      .ReturnsAsync(new GameStateResponse(
        GameId:          42,
        Stage:           "Finished",
        CurrentPlayerId: 7,
        HostPlayerId:    1,
        TurnScore:       0,
        Scoreboard:      [new PlayerScore(7, "Alice", 10_000)],
        Winner:          new WinnerResponse(7, "Alice", 10_000),
        TableCenter:     [],
        DiceKept:        [],
        DiceSetAside:    []));

    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 7, PlayerName: "Alice"));

    State.GameStage.Should().Be("Finished");
    State.WinnerName.Should().Be("Alice");
    State.IsGameOver.Should().BeTrue();
  }

  [Fact]
  public async Task LeaveStateUntouched_WhenGameNoLongerExists()
  {
    Mock.Get(GameService)
      .Setup(s => s.GetGameStateAsync(It.IsAny<int>()))
      .ReturnsAsync(default(GameStateResponse));

    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 7, PlayerName: "Alice"));

    // No identity is set, so the page treats this as "not joined" and shows the join form.
    State.PlayerName.Value.Should().BeEmpty();
    State.GameId.Value.Should().Be(0);
  }

  // #242 — missed-broadcast recovery: a resync after (re)joining the hub reports whether the server
  // snapshot moved any shared part of the view, i.e. whether this client had missed a broadcast.
  private List<(string Name, IReadOnlyDictionary<string, string?> Props)> Resyncs()
  {
    var tracked = new List<(string, IReadOnlyDictionary<string, string?>)>();
    Telemetry
      .Setup(t => t.TrackIntentAsync("Realtime.Resynced", It.IsAny<IReadOnlyDictionary<string, string?>>()))
      .Callback<string, IReadOnlyDictionary<string, string?>>((n, p) => tracked.Add((n, p)))
      .Returns(Task.CompletedTask);
    return tracked;
  }

  [Fact]
  public async Task ReportARecovery_WhenTheResyncMovedTheSharedView()
  {
    var resyncs = Resyncs();
    Mock.Get(GameService).SetupSequence(s => s.GetGameStateAsync(It.IsAny<int>()))
      .ReturnsAsync(Snapshot(currentPlayerId: 1))
      .ReturnsAsync(Snapshot(currentPlayerId: 7) with { TurnNumber = 2 });
    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 7, PlayerName: "Alice"));

    // The turn passed while this client was not in the hub group: the resync heals it.
    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 7, PlayerName: "Alice", IsResync: true));

    var (_, props) = resyncs.Should().ContainSingle().Subject;
    props["recovered"].Should().Be("true");
    props["drift"].Should().Be("currentPlayer,turn");
    props["GameId"].Should().Be("42");
    props["PlayerId"].Should().Be("7");
  }

  [Fact]
  public async Task ReportNoRecovery_WhenTheResyncFoundNothingMissed()
  {
    var resyncs = Resyncs();
    Mock.Get(GameService)
      .Setup(s => s.GetGameStateAsync(It.IsAny<int>()))
      .ReturnsAsync(Snapshot(currentPlayerId: 1));
    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 7, PlayerName: "Alice"));

    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 7, PlayerName: "Alice", IsResync: true));

    var (_, props) = resyncs.Should().ContainSingle().Subject;
    props["recovered"].Should().Be("false");
    props["drift"].Should().BeEmpty();
  }

  [Fact]
  public async Task NotMistakeARollWithinTheTurnForARecovery()
  {
    // The client keeps GameStage current only for lobby vs. play; the server's Rolling ↔ Keeping
    // flips within a turn reach no client, so they must not read as a missed broadcast.
    var resyncs = Resyncs();
    Mock.Get(GameService).SetupSequence(s => s.GetGameStateAsync(It.IsAny<int>()))
      .ReturnsAsync(Snapshot(currentPlayerId: 1, stage: "Rolling"))
      .ReturnsAsync(Snapshot(currentPlayerId: 1, stage: "Keeping"));
    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 7, PlayerName: "Alice"));

    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 7, PlayerName: "Alice", IsResync: true));

    resyncs.Should().ContainSingle().Subject.Props["recovered"].Should().Be("false");
  }

  [Fact]
  public async Task ReportARecovery_WhenTheGameLeftTheLobbyUnseen()
  {
    var resyncs = Resyncs();
    Mock.Get(GameService).SetupSequence(s => s.GetGameStateAsync(It.IsAny<int>()))
      .ReturnsAsync(Snapshot(currentPlayerId: 1, stage: "WaitingForPlayers"))
      .ReturnsAsync(Snapshot(currentPlayerId: 1, stage: "Rolling"));
    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 7, PlayerName: "Alice"));

    // GameBegan was missed (the #236 connect race): the resync moves the player out of the lobby.
    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 7, PlayerName: "Alice", IsResync: true));

    var (_, props) = resyncs.Should().ContainSingle().Subject;
    props["recovered"].Should().Be("true");
    props["drift"].Should().Be("phase");
  }

  [Fact]
  public async Task NotMeasureAPageRestore()
  {
    var resyncs = Resyncs();
    Mock.Get(GameService)
      .Setup(s => s.GetGameStateAsync(It.IsAny<int>()))
      .ReturnsAsync(Snapshot(currentPlayerId: 1) with { Winner = new WinnerResponse(1, "Host", 10_000) });

    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 7, PlayerName: "Alice"));

    resyncs.Should().BeEmpty();
  }

  // #417 — the reconcile after joining the hub (#236) awaits GET /api/games/{id}; the client is
  // already in the game group, so a broadcast can land while that read is in flight. Here the host
  // begins the game after the server read the lobby snapshot but before the response is applied:
  // GameBegan arrives first, and the stale lobby snapshot must not put the player back in the lobby.
  [Fact]
  public async Task KeepABroadcastThatArrivedWhileTheResyncWasInFlight()
  {
    await RestoreInLobbyAsPlayer(2);
    var staleRead = new TaskCompletionSource<GameStateResponse?>();
    // Read again now, the server is at least as new as the broadcast that superseded the first read.
    Mock.Get(GameService).SetupSequence(s => s.GetGameStateAsync(It.IsAny<int>()))
      .Returns(staleRead.Task)
      .ReturnsAsync(Snapshot(currentPlayerId: 1, stage: "Rolling") with { TurnNumber = 1, Version = 4 });

    var resync = Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 2, PlayerName: "Bob", IsResync: true));
    await Sender.Send(new GameState.RemoteGameBegan.Action(new LobbyStateResponse(
      GameId: 42, Stage: "Rolling", Roster: [new(1, "Alice"), new(2, "Bob")],
      HostPlayerId: 1, CurrentPlayerId: 1, TurnNumber: 1, Version: 4)));
    staleRead.SetResult(Snapshot(currentPlayerId: 1, stage: "WaitingForPlayers") with { Version = 3 });
    await resync;

    State.IsInLobby.Should().BeFalse("the newer GameBegan broadcast wins over a snapshot read before it");
    State.GameStage.Should().Be("Rolling");
    State.CurrentPlayerId.Should().Be(1);
    State.TurnNumber.Should().Be(1);
  }

  // The same race on a turn change: TurnChanged lands while the reconnect resync is in flight.
  [Fact]
  public async Task KeepATurnChangeThatArrivedWhileTheResyncWasInFlight()
  {
    await RestoreInLobbyAsPlayer(2);
    var staleRead = new TaskCompletionSource<GameStateResponse?>();
    Mock.Get(GameService).SetupSequence(s => s.GetGameStateAsync(It.IsAny<int>()))
      .Returns(staleRead.Task)
      .ReturnsAsync(Snapshot(currentPlayerId: 2, stage: "Rolling") with { TurnNumber = 2, Version = 6 });

    var resync = Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 2, PlayerName: "Bob", IsResync: true));
    await Sender.Send(new GameState.RemoteTurnChanged.Action(new PassTurnResponse(
      GameId: 42, PlayerId: 1, NewScore: 300, Winner: null, CurrentPlayerId: 2,
      Scoreboard: [new PlayerScore(1, "Alice", 300), new PlayerScore(2, "Bob", 0)], TurnNumber: 2, Version: 6)));
    staleRead.SetResult(Snapshot(currentPlayerId: 1, stage: "Keeping") with { Version = 5 });
    await resync;

    State.IsMyTurn.Should().BeTrue("the turn change pushed during the resync is newer than the snapshot");
    State.TurnNumber.Should().Be(2);
  }

  // Live broadcasts keep landing during every read: keep what they pushed — they are what keeps the
  // view current. #418 re-read up to three times and then gave up; since #422 the version guard
  // drops the older snapshot outright, so one read is enough and nothing is read again.
  [Fact]
  public async Task KeepTheBroadcastsAndStopReading_WhenEveryReadIsOvertaken()
  {
    await RestoreInLobbyAsPlayer(2);
    var reads = 0;
    Mock.Get(GameService).Setup(s => s.GetGameStateAsync(It.IsAny<int>()))
      .Returns(async () =>
      {
        reads++;
        await Sender.Send(new GameState.RemoteGameBegan.Action(new LobbyStateResponse(
          GameId: 42, Stage: "Rolling", Roster: [new(1, "Alice"), new(2, "Bob")],
          HostPlayerId: 1, CurrentPlayerId: 1, TurnNumber: 1, Version: 4)));
        return Snapshot(currentPlayerId: 1, stage: "WaitingForPlayers") with { Version = 3 };
      });

    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 2, PlayerName: "Bob", IsResync: true));

    reads.Should().Be(1);
    State.IsInLobby.Should().BeFalse();
  }

  // A resync with nothing pushed meanwhile still applies the snapshot (the #236 recovery).
  [Fact]
  public async Task ApplyTheResyncSnapshot_WhenNoBroadcastArrivedMeanwhile()
  {
    await RestoreInLobbyAsPlayer(2);
    Mock.Get(GameService).Setup(s => s.GetGameStateAsync(It.IsAny<int>()))
      .ReturnsAsync(Snapshot(currentPlayerId: 1, stage: "Rolling") with { Version = 4 });

    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: 2, PlayerName: "Bob", IsResync: true));

    State.GameStage.Should().Be("Rolling");
  }

  private async Task RestoreInLobbyAsPlayer(int playerId)
  {
    Mock.Get(GameService).Setup(s => s.GetGameStateAsync(It.IsAny<int>()))
      .ReturnsAsync(Snapshot(currentPlayerId: 1, stage: "WaitingForPlayers") with { Version = 3 });
    await Sender.Send(new GameState.RestoreGameState.Action(PlayerId: playerId, PlayerName: "Bob"));
  }
}
