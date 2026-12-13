using FluentAssertions;
using Moq;
using HotDice.Ui.Features;
using HotDice.Ui.Services;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.SpaTests.Handlers.VersionedSnapshots;

// #422 — the store applies server snapshots monotonically: every source (a SignalR broadcast, the
// player's own command response, a restore) carries the game stream's version, and one older than
// what the store already shows is dropped, whatever order the network delivered them in. One test
// per failure mode of the issue that reproduces at the handler level.
public class ApplyShould : HandlerTestContext
{
  private const int Game = 42;
  private const int Alice = 1;
  private const int Bob = 2;
  private const int Carol = 3;

  private static readonly PlayerScore[] ThreeSeated =
    [new(Alice, "Alice", 300), new(Bob, "Bob", 0), new(Carol, "Carol", 0)];

  private static GameStateResponse Table(long version, int current, int turn, int[] center, int[]? setAside = null,
    string stage = "Keeping", PlayerScore[]? scoreboard = null) =>
    new(GameId: Game, Stage: stage, CurrentPlayerId: current, HostPlayerId: Alice, TurnScore: 0,
      Scoreboard: scoreboard ?? ThreeSeated, Winner: null, TableCenter: center, DiceKept: [],
      DiceSetAside: setAside ?? [], TurnNumber: turn, Version: version);

  private static PassTurnResponse Turn(long version, int passedBy, int current, int turn, PlayerScore[] scoreboard) =>
    new(GameId: Game, PlayerId: passedBy, NewScore: 300, Winner: null, CurrentPlayerId: current,
      Scoreboard: scoreboard, TurnNumber: turn, Version: version);

  private static PlayerAbandonedResponse Abandoned(long version, int leaver, int current, int turn, PlayerScore[] scoreboard) =>
    new(GameId: Game, PlayerId: leaver, PlayerName: "Carol", Stage: "Rolling", CurrentPlayerId: current,
      Scoreboard: scoreboard, Winner: null, TurnNumber: turn, Version: version);

  private static LobbyStateResponse Lobby(long version, params LobbyPlayer[] roster) =>
    new(GameId: Game, Stage: "WaitingForPlayers", Roster: roster, HostPlayerId: Alice, CurrentPlayerId: Alice,
      TurnNumber: 0, Version: version);

  private async Task RestoreAs(int playerId, string name, GameStateResponse snapshot)
  {
    Mock.Get(GameService).Setup(s => s.GetGameStateAsync(It.IsAny<int>())).ReturnsAsync(snapshot);
    await Sender.Send(new GameState.RestoreGameState.Action(playerId, name));
  }

  // ── 1. Broadcasts delivered out of order ─────────────────────────────────────────────────────

  // Alice keeps (v7) then passes (v8) quickly; the two notifications race through separate
  // handler chains and the spectator receives TurnChanged before the older TableChanged.
  [Fact]
  public async Task DropAnOlderTableChange_ThatArrivesAfterTheTurnMovedOn()
  {
    await RestoreAs(Carol, "Carol", Table(version: 5, current: Alice, turn: 1, center: [1, 5, 3]));

    await Sender.Send(new GameState.RemoteTurnChanged.Action(Turn(8, passedBy: Alice, current: Bob, turn: 2, ThreeSeated)));
    await Sender.Send(new GameState.RemoteTableChanged.Action(Table(version: 7, current: Alice, turn: 1, center: [3])));

    State.CurrentPlayerId.Should().Be(Bob, "the turn change (v8) is newer than the table change (v7)");
    State.TurnNumber.Should().Be(2);
    State.DiceInPlay.Should().BeEmpty("Bob has not rolled yet; Alice's old dice must not come back");
  }

  [Fact]
  public async Task DropAnOlderTableChange_ThatArrivesAfterANewerOne()
  {
    await RestoreAs(Carol, "Carol", Table(version: 5, current: Alice, turn: 1, center: [1, 5, 3]));

    await Sender.Send(new GameState.RemoteTableChanged.Action(Table(version: 7, current: Alice, turn: 1, center: [1, 5, 3], setAside: [1, 5])));
    await Sender.Send(new GameState.RemoteTableChanged.Action(Table(version: 6, current: Alice, turn: 1, center: [1, 5, 3], setAside: [1])));

    State.DiceInPlay.Count(d => d.IsSelected).Should().Be(2, "the v7 selection is newer than v6's");
  }

  [Fact]
  public async Task NeverShrinkTheLobbyRoster_WhenAnOlderJoinArrivesLast()
  {
    await Sender.Send(new GameState.RemotePlayerJoined.Action(Lobby(4, new(Alice, "Alice"), new(Bob, "Bob"), new(Carol, "Carol"))));
    await Sender.Send(new GameState.RemotePlayerJoined.Action(Lobby(3, new(Alice, "Alice"), new(Bob, "Bob"))));

    State.Roster.Select(p => p.Name).Should().Equal("Alice", "Bob", "Carol");
  }

  // ── 3. A restore races broadcasts ────────────────────────────────────────────────────────────

  // #418 retried a read overtaken by a broadcast, but nothing stopped a broadcast that was older
  // than a restore already applied (sent before the restore's read, delivered after it).
  [Fact]
  public async Task DropABroadcastOlderThanTheRestoreAlreadyApplied()
  {
    await RestoreAs(Carol, "Carol", Table(version: 9, current: Bob, turn: 2, center: [], stage: "Rolling"));

    await Sender.Send(new GameState.RemoteTableChanged.Action(Table(version: 7, current: Alice, turn: 1, center: [2, 2])));

    State.CurrentPlayerId.Should().Be(Bob);
    State.TurnNumber.Should().Be(2);
    State.DiceInPlay.Should().BeEmpty();
  }

  // ── 4. Restores overlap ──────────────────────────────────────────────────────────────────────

  // Page load, hub connect, a reconnect and an app resume can each trigger a restore. They run one
  // at a time, and the slow, older first read can no longer land after a newer one.
  [Fact]
  public async Task RunOneRestoreAtATime_AndNeverLetAnOlderReadWin()
  {
    var firstRead  = new TaskCompletionSource<GameStateResponse?>();
    var secondRead = new TaskCompletionSource<GameStateResponse?>();
    var inFlight = 0;
    var maxInFlight = 0;
    var reads = new Queue<TaskCompletionSource<GameStateResponse?>>([firstRead, secondRead]);
    Mock.Get(GameService).Setup(s => s.GetGameStateAsync(It.IsAny<int>())).Returns(async () =>
    {
      maxInFlight = Math.Max(maxInFlight, ++inFlight);
      try { return await reads.Dequeue().Task; }
      finally { inFlight--; }
    });

    var pageLoad = Sender.Send(new GameState.RestoreGameState.Action(Carol, "Carol"));
    var reconnect = Sender.Send(new GameState.RestoreGameState.Action(Carol, "Carol", IsResync: true));
    secondRead.SetResult(Table(version: 6, current: Bob, turn: 2, center: [], stage: "Rolling"));
    firstRead.SetResult(Table(version: 5, current: Alice, turn: 1, center: [4]));
    await Task.WhenAll(pageLoad, reconnect);

    maxInFlight.Should().Be(1, "a restore triggered while another is in flight waits for it");
    State.CurrentPlayerId.Should().Be(Bob, "the newer snapshot (v6) wins whichever read finished last");
    State.TurnNumber.Should().Be(2);
  }

  // ── 5. The player's own command response races a foreign broadcast ──────────────────────────

  // Alice passes (v10); Carol abandons right after (v11), and her broadcast reaches Alice before
  // Alice's own PassTurn response does.
  [Fact]
  public async Task DropTheOwnPassResponse_WhenANewerForeignBroadcastArrivedFirst()
  {
    await RestoreAs(Alice, "Alice", Table(version: 9, current: Alice, turn: 1, center: [1, 5]));
    var response = new TaskCompletionSource<PassTurnResponse>();
    Mock.Get(GameService).Setup(s => s.PassTurnAsync(It.IsAny<int>(), It.IsAny<int>())).Returns(response.Task);
    PlayerScore[] withoutCarol = [new(Alice, "Alice", 300), new(Bob, "Bob", 0)];

    var pass = Sender.Send(new GameState.PassTurn.Action());
    await Sender.Send(new GameState.RemotePlayerAbandoned.Action(Abandoned(11, leaver: Carol, current: Bob, turn: 2, withoutCarol)));
    response.SetResult(Turn(10, passedBy: Alice, current: Bob, turn: 2, ThreeSeated));
    await pass;

    State.Scoreboard.Select(p => p.Name).Should().Equal(["Alice", "Bob"], "Carol left after the pass (v11 > v10)");
  }

  // Carol abandoned (v9) before Alice passed (v10); the broadcast was delayed past the response.
  [Fact]
  public async Task DropAForeignBroadcastOlderThanTheOwnPassResponse()
  {
    await RestoreAs(Alice, "Alice", Table(version: 8, current: Alice, turn: 1, center: [1, 5]));
    PlayerScore[] withoutCarol = [new(Alice, "Alice", 300), new(Bob, "Bob", 0)];
    Mock.Get(GameService).Setup(s => s.PassTurnAsync(It.IsAny<int>(), It.IsAny<int>()))
      .ReturnsAsync(Turn(10, passedBy: Alice, current: Bob, turn: 2, withoutCarol));

    await Sender.Send(new GameState.PassTurn.Action());
    await Sender.Send(new GameState.RemotePlayerAbandoned.Action(Abandoned(9, leaver: Carol, current: Alice, turn: 1, withoutCarol)));

    State.CurrentPlayerId.Should().Be(Bob, "the pass (v10) is newer than Carol's departure (v9)");
    State.IsMyTurn.Should().BeFalse();
    State.TurnNumber.Should().Be(2);
  }

  // ── The in-turn player's local selection is theirs: the guard never discards it ──────────────
  [Fact]
  public async Task KeepTheInTurnPlayersSelection_WhenANewerResyncArrives()
  {
    await RestoreAs(Alice, "Alice", Table(version: 5, current: Alice, turn: 1, center: [1, 5, 3]));
    await Sender.Send(new GameState.SetDiceAside.Action(State.DiceInPlay[0], Selected: true));

    Mock.Get(GameService).Setup(s => s.GetGameStateAsync(It.IsAny<int>()))
      .ReturnsAsync(Table(version: 6, current: Alice, turn: 1, center: [1, 5, 3], setAside: [1]));
    await Sender.Send(new GameState.RestoreGameState.Action(Alice, "Alice", IsResync: true));

    State.DiceInPlay.Where(d => d.IsSelected).Select(d => (int)d.Value).Should().Equal(1);
  }

  [Fact]
  public async Task ApplyTheOwnKeep_EvenWhenItsBroadcastEchoArrivedFirst()
  {
    await RestoreAs(Alice, "Alice", Table(version: 5, current: Alice, turn: 1, center: [1, 5, 3]));
    await Sender.Send(new GameState.SetDiceAside.Action(State.DiceInPlay[0], Selected: true));
    var keep = new TaskCompletionSource<KeepDiceResponse>();
    Mock.Get(GameService).Setup(s => s.KeepDiceAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<IEnumerable<int>>()))
      .Returns(keep.Task);

    var keeping = Sender.Send(new GameState.KeepDice.Action());
    await Sender.Send(new GameState.RemoteTableChanged.Action(Table(version: 7, current: Alice, turn: 1, center: [5, 3], stage: "Rolling")));
    keep.SetResult(new KeepDiceResponse(Game, TurnScore: 100, Version: 7));
    await keeping;

    State.TurnScore.Value.Should().Be(100);
    State.DiceInPlay.Select(d => (int)d.Value).Should().Equal(5, 3);
  }

  // The host's own GameBegan broadcast can beat the BeginGame response; the response (same version)
  // is then dropped, so the broadcast must leave the host ready to roll just as the response would.
  [Fact]
  public async Task LetTheHostRoll_WhenTheirGameBeganBroadcastBeatTheBeginResponse()
  {
    await RestoreAs(Alice, "Alice", Table(version: 3, current: Alice, turn: 0, center: [], stage: "WaitingForPlayers"));
    var begin = new TaskCompletionSource<LobbyStateResponse>();
    Mock.Get(GameService).Setup(s => s.BeginGameAsync(It.IsAny<int>(), It.IsAny<int>())).Returns(begin.Task);
    var began = Lobby(4, new(Alice, "Alice"), new(Bob, "Bob")) with { Stage = "Rolling", TurnNumber = 1 };

    var beginning = Sender.Send(new GameState.BeginGame.Action());
    await Sender.Send(new GameState.RemoteGameBegan.Action(began));
    begin.SetResult(began);
    await beginning;

    State.IsInLobby.Should().BeFalse();
    State.CanRoll.Should().BeTrue("play begins with the first player awaiting a roll");
  }

  // ── Version bookkeeping ──────────────────────────────────────────────────────────────────────

  // A server built before #422 sends no version (0): such a payload is applied as before.
  [Fact]
  public async Task ApplyAnUnversionedSnapshot()
  {
    await RestoreAs(Carol, "Carol", Table(version: 5, current: Alice, turn: 1, center: [1]));

    await Sender.Send(new GameState.RemoteTurnChanged.Action(Turn(0, passedBy: Alice, current: Bob, turn: 2, ThreeSeated)));

    State.CurrentPlayerId.Should().Be(Bob);
  }

  // Versions are per game stream: once the player leaves (or opens another game), the next game's
  // snapshots start again from its own low versions.
  [Fact]
  public async Task StartFromScratch_AfterLeavingTheGame()
  {
    await RestoreAs(Carol, "Carol", Table(version: 30, current: Alice, turn: 9, center: [1]));
    await Sender.Send(new GameState.LeaveGame.Action());
    await Sender.Send(new GameState.SetGameId.Action(new GameId(43)));

    await RestoreAs(Carol, "Carol", Table(version: 4, current: Bob, turn: 1, center: [], stage: "Rolling") with { GameId = 43 });

    State.CurrentPlayerId.Should().Be(Bob);
    State.TurnNumber.Should().Be(1);
  }

  // A restore read for the previous game lands after the player opened another one (a stale read,
  // or one shared with a restore queued for the new game): it must not pull the view back.
  [Fact]
  public async Task DropASnapshotOfAnotherGame_AndReadTheOpenGameOnItsOwn()
  {
    var gameARead = new TaskCompletionSource<GameStateResponse?>();
    Mock.Get(GameService).Setup(s => s.GetGameStateAsync(Game)).Returns(gameARead.Task);
    Mock.Get(GameService).Setup(s => s.GetGameStateAsync(43))
      .ReturnsAsync(Table(version: 4, current: Bob, turn: 1, center: [], stage: "Rolling") with { GameId = 43 });
    await Sender.Send(new GameState.SetGameId.Action(new GameId(Game)));

    var restoreA = Sender.Send(new GameState.RestoreGameState.Action(Carol, "Carol"));
    await Sender.Send(new GameState.SetGameId.Action(new GameId(43)));
    var restoreB = Sender.Send(new GameState.RestoreGameState.Action(Carol, "Carol"));
    gameARead.SetResult(Table(version: 30, current: Alice, turn: 9, center: [1]));
    await Task.WhenAll(restoreA, restoreB);

    State.GameId.Value.Should().Be(43, "the open game is 43; game 42's snapshot is not this view's");
    State.CurrentPlayerId.Should().Be(Bob);
    Mock.Get(GameService).Verify(s => s.GetGameStateAsync(43), Times.Once);
  }

  [Fact]
  public async Task StartFromScratch_WhenAnotherGameIsOpened()
  {
    await RestoreAs(Carol, "Carol", Table(version: 30, current: Alice, turn: 9, center: [1]));
    await Sender.Send(new GameState.SetGameId.Action(new GameId(43)));

    await RestoreAs(Carol, "Carol", Table(version: 4, current: Bob, turn: 1, center: [], stage: "Rolling") with { GameId = 43 });

    State.CurrentPlayerId.Should().Be(Bob);
  }
}
