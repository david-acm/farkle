using FluentAssertions;
using Moq;
using HotDice.Ui.Features;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.SpaTests.Handlers.VersionedSnapshots;

// #433 — once a handler passes ShouldApply(N) the store records version N, and every other payload
// at N is dropped as "not newer". GameNotifier re-reads the LATEST snapshot for each broadcast, so a
// late notification can carry a later version than the command that caused it — including the
// version that ended the game. A handler that claims a version must therefore apply the whole shared
// view its payload carries (stage, turn, scoreboard, roster, winner, a spectator's table), or the
// part it skipped is lost for good: a finished game never gets a newer version.
public class SharedViewShould : HandlerTestContext
{
  private const int Game = 42;
  private const int Alice = 1, Bob = 2, Carol = 3;

  private static readonly WinnerResponse AliceWon = new(Alice, "Alice", 10_050);

  private static GameStateResponse Table(long version, int current, int turn, int[] center, string stage,
    PlayerScore[] scoreboard, WinnerResponse? winner = null, int host = Alice) =>
    new(GameId: Game, Stage: stage, CurrentPlayerId: current, HostPlayerId: host, TurnScore: 0,
      Scoreboard: scoreboard, Winner: winner, TableCenter: center, DiceKept: [], DiceSetAside: [],
      TurnNumber: turn, Version: version);

  private async Task RestoreAs(int playerId, string name, GameStateResponse snapshot)
  {
    Mock.Get(GameService).Setup(s => s.GetGameStateAsync(It.IsAny<int>())).ReturnsAsync(snapshot);
    await Sender.Send(new GameState.RestoreGameState.Action(playerId, name));
  }

  // ── The reproductions (#424's chaos run) ─────────────────────────────────────────────────────

  // Two players. Alice keeps; the keep's TableChanged is handled after Bob abandons, so it carries
  // the finished game (v9). The PlayerAbandoned broadcast that announces the winner is also v9.
  [Fact]
  public async Task ShowTheWinner_WhenACoalescedTableChangeBeatsTheAbandonThatEndedTheGame()
  {
    PlayerScore[] both = [new(Alice, "Alice", 10_000), new(Bob, "Bob", 0)];
    PlayerScore[] aliceAlone = [new(Alice, "Alice", 10_050)];
    await RestoreAs(Alice, "Alice", Table(version: 8, current: Alice, turn: 5, center: [1, 5, 3], stage: "Keeping", both));

    await Sender.Send(new GameState.RemoteTableChanged.Action(
      Table(version: 9, current: Alice, turn: 5, center: [3], stage: "Finished", aliceAlone, AliceWon)));
    await Sender.Send(new GameState.RemotePlayerAbandoned.Action(new PlayerAbandonedResponse(
      Game, PlayerId: Bob, PlayerName: "Bob", Stage: "Finished", CurrentPlayerId: Alice, Scoreboard: aliceAlone,
      Winner: AliceWon, TurnNumber: 5, Version: 9)));

    State.WinnerName.Should().Be("Alice", "the v9 table change carried the finished game, winner included");
    State.IsGameOver.Should().BeTrue();
    State.Roster.Select(p => p.Name).Should().Equal("Alice");
  }

  // Alice's winning pass: Bob (spectating) gets the keep's TableChanged re-read after the pass, at
  // the pass's version, before the TurnChanged that announces the winner.
  [Fact]
  public async Task ShowTheWinner_WhenACoalescedTableChangeBeatsTheWinningTurnChange()
  {
    PlayerScore[] before = [new(Alice, "Alice", 9_800), new(Bob, "Bob", 0)];
    PlayerScore[] after  = [new(Alice, "Alice", 10_050), new(Bob, "Bob", 0)];
    await RestoreAs(Bob, "Bob", Table(version: 8, current: Alice, turn: 5, center: [1, 5, 3], stage: "Keeping", before));

    await Sender.Send(new GameState.RemoteTableChanged.Action(
      Table(version: 9, current: Bob, turn: 6, center: [], stage: "Finished", after, AliceWon)));
    await Sender.Send(new GameState.RemoteTurnChanged.Action(new PassTurnResponse(
      Game, PlayerId: Alice, NewScore: 10_050, Winner: AliceWon, CurrentPlayerId: Bob, Scoreboard: after,
      TurnNumber: 6, Version: 9)));

    State.WinnerName.Should().Be("Alice");
    State.Scoreboard.Single(p => p.PlayerId == Alice).Score.Should().Be(10_050);
  }

  // The same race on the winner's own screen: the coalesced TableChanged beats their PassTurn response.
  [Fact]
  public async Task ShowTheWinner_WhenACoalescedTableChangeBeatsTheWinnersOwnPassResponse()
  {
    PlayerScore[] before = [new(Alice, "Alice", 9_800), new(Bob, "Bob", 0)];
    PlayerScore[] after  = [new(Alice, "Alice", 10_050), new(Bob, "Bob", 0)];
    await RestoreAs(Alice, "Alice", Table(version: 8, current: Alice, turn: 5, center: [1, 5, 3], stage: "Keeping", before));
    var response = new TaskCompletionSource<PassTurnResponse>();
    Mock.Get(GameService).Setup(s => s.PassTurnAsync(It.IsAny<int>(), It.IsAny<int>())).Returns(response.Task);

    var pass = Sender.Send(new GameState.PassTurn.Action());
    await Sender.Send(new GameState.RemoteTableChanged.Action(
      Table(version: 9, current: Bob, turn: 6, center: [], stage: "Finished", after, AliceWon)));
    response.SetResult(new PassTurnResponse(Game, Alice, 10_050, AliceWon, CurrentPlayerId: Bob, Scoreboard: after,
      TurnNumber: 6, Version: 9));
    await pass;

    State.WinnerName.Should().Be("Alice");
    State.IsMyTurn.Should().BeFalse();
  }

  // A PlayerJoined notification handled long after the join re-reads the finished game: its
  // lobby-shaped payload carries the v9 stage and roster but no scores or winner, so it must not
  // claim v9 — the PlayerAbandoned at v9 that announces the winner still applies.
  [Fact]
  public async Task ShowTheWinner_WhenALateLobbyBroadcastCarriesTheFinishedGamesVersion()
  {
    PlayerScore[] both = [new(Alice, "Alice", 10_000), new(Bob, "Bob", 0)];
    PlayerScore[] aliceAlone = [new(Alice, "Alice", 10_050)];
    await RestoreAs(Alice, "Alice", Table(version: 8, current: Alice, turn: 5, center: [1, 5, 3], stage: "Keeping", both));

    await Sender.Send(new GameState.RemotePlayerJoined.Action(new LobbyStateResponse(
      Game, "Finished", [new(Alice, "Alice")], HostPlayerId: Alice, CurrentPlayerId: Alice, TurnNumber: 5, Version: 9)));
    await Sender.Send(new GameState.RemotePlayerAbandoned.Action(new PlayerAbandonedResponse(
      Game, PlayerId: Bob, PlayerName: "Bob", Stage: "Finished", CurrentPlayerId: Alice, Scoreboard: aliceAlone,
      Winner: AliceWon, TurnNumber: 5, Version: 9)));

    State.WinnerName.Should().Be("Alice");
    State.Scoreboard.Single().Score.Should().Be(10_050);
  }

  // A partial payload doesn't claim its version, but it still moves the view forward: an older
  // lobby payload delivered after it (a join from before the game began) must not undo it.
  [Fact]
  public async Task StayInPlay_WhenAnOlderJoinArrivesAfterTheGameBegan()
  {
    await Sender.Send(new GameState.RemotePlayerJoined.Action(new LobbyStateResponse(
      Game, "WaitingForPlayers", [new(Alice, "Alice"), new(Bob, "Bob")], Alice, Alice, Version: 2)));

    await Sender.Send(new GameState.RemoteGameBegan.Action(new LobbyStateResponse(
      Game, "Rolling", [new(Alice, "Alice"), new(Bob, "Bob"), new(Carol, "Carol")], Alice, Alice, TurnNumber: 1, Version: 4)));
    await Sender.Send(new GameState.RemotePlayerJoined.Action(new LobbyStateResponse(
      Game, "WaitingForPlayers", [new(Alice, "Alice"), new(Bob, "Bob"), new(Carol, "Carol")], Alice, Alice, Version: 3)));

    State.IsInLobby.Should().BeFalse("the game began at v4; the v3 join is older");
    State.TurnNumber.Should().Be(1);
  }

  // The host's BeginGame response repeats the GameBegan broadcast they already applied (same
  // version). Applying it again would undo a roll the host made in between.
  [Fact]
  public async Task KeepTheHostsRoll_WhenTheirBeginResponseRepeatsTheBroadcast()
  {
    await RestoreAs(Alice, "Alice", Table(version: 3, current: Alice, turn: 0, center: [], stage: "WaitingForPlayers",
      [new(Alice, "Alice", 0), new(Bob, "Bob", 0)]));
    var begin = new TaskCompletionSource<LobbyStateResponse>();
    Mock.Get(GameService).Setup(s => s.BeginGameAsync(It.IsAny<int>(), It.IsAny<int>())).Returns(begin.Task);
    Mock.Get(GameService).Setup(s => s.RollDiceAsync(It.IsAny<int>(), It.IsAny<int>()))
      .ReturnsAsync(Ardalis.Result.Result<IList<Blazor.Dice.DieValue>>.Success(
        [Blazor.Dice.DieValue.One, Blazor.Dice.DieValue.Two]));
    var began = new LobbyStateResponse(Game, "Rolling", [new(Alice, "Alice"), new(Bob, "Bob")], Alice, Alice, TurnNumber: 1, Version: 4);

    var beginning = Sender.Send(new GameState.BeginGame.Action());
    await Sender.Send(new GameState.RemoteGameBegan.Action(began));
    await Sender.Send(new GameState.RollDice.Action());
    begin.SetResult(began);
    await beginning;

    State.CanRoll.Should().BeFalse("the host already rolled");
    State.DiceInPlay.Should().HaveCount(2);
  }

  // ── The invariant: a handler that claims a version applies every shared field it carries ─────

  // The store starts on one view (v5, Carol spectating Alice's turn) and every case delivers a
  // newer one (v9) that differs in every field. Lobby-shaped payloads carry no scores or winner,
  // so those two are checked only where the payload has them — and a lobby-shaped payload past the
  // lobby is partial: it applies what it carries without claiming v9, so a full payload at v9 can
  // still apply in full.
  public static TheoryData<string> VersionedHandlers =>
  [
    "RemoteTableChanged", "RemoteTableChanged (rolled)", "RemoteTableChanged (in-turn player)",
    "RemoteTurnChanged", "RemotePlayerAbandoned", "RemoteGameBegan", "RemotePlayerJoined",
    "RestoreGameState", "PassTurn", "BeginGame", "JoinPlayer",
  ];

  private sealed record Expected(
    string Stage, int CurrentPlayerId, int TurnNumber, int? HostPlayerId, string[] Names,
    int[]? Scores = null, bool HasWinner = false, string? Winner = null, int[]? Table = null, bool Claims = true);

  private static readonly PlayerScore[] OldScores = [new(Alice, "Alice", 300), new(Bob, "Bob", 0), new(Carol, "Carol", 0)];
  private static readonly PlayerScore[] NewScores = [new(Bob, "Bob", 10_050), new(Carol, "Carol", 50)];
  private static readonly WinnerResponse BobWon = new(Bob, "Bob", 10_050);
  private static readonly LobbyPlayer[] NewRoster = [new(Bob, "Bob"), new(Carol, "Carol")];

  [Theory]
  [MemberData(nameof(VersionedHandlers))]
  public async Task ApplyEverySharedFieldThePayloadCarries(string handler)
  {
    var asPlayer = handler == "RemoteTableChanged (in-turn player)" ? Bob : Carol;
    var name     = asPlayer == Bob ? "Bob" : "Carol";
    await RestoreAs(asPlayer, name, Table(version: 5, current: asPlayer == Bob ? Bob : Alice, turn: 1,
      center: [1, 5, 3], stage: "Keeping", OldScores));
    var table  = Table(version: 9, current: Bob, turn: 4, center: [2, 2], stage: "Finished", NewScores, BobWon, host: Bob);
    var passed = new PassTurnResponse(Game, Alice, 300, BobWon, CurrentPlayerId: Bob, Scoreboard: NewScores, TurnNumber: 4, Version: 9);
    var lobby  = new LobbyStateResponse(Game, "Rolling", NewRoster, HostPlayerId: Bob, CurrentPlayerId: Bob, TurnNumber: 1, Version: 9);
    string[] newNames = ["Bob", "Carol"];
    int[] newScores = [10_050, 50];

    var expected = handler switch
    {
      "RemoteTableChanged" => await Send(new GameState.RemoteTableChanged.Action(table),
        new Expected("Finished", Bob, 4, Bob, newNames, newScores, true, "Bob", Table: [2, 2])),
      "RemoteTableChanged (rolled)" => await Send(new GameState.RemoteTableChanged.Action(table, Animate: true),
        new Expected("Finished", Bob, 4, Bob, newNames, newScores, true, "Bob", Table: [2, 2])),
      "RemoteTableChanged (in-turn player)" => await Send(new GameState.RemoteTableChanged.Action(table),
        new Expected("Finished", Bob, 4, Bob, newNames, newScores, true, "Bob")),
      "RemoteTurnChanged" => await Send(new GameState.RemoteTurnChanged.Action(passed),
        new Expected("Finished", Bob, 4, null, newNames, newScores, true, "Bob")),
      "RemotePlayerAbandoned" => await Send(new GameState.RemotePlayerAbandoned.Action(new PlayerAbandonedResponse(
          Game, Alice, "Alice", "Finished", Bob, NewScores, BobWon, TurnNumber: 4, Version: 9)),
        new Expected("Finished", Bob, 4, null, newNames, newScores, true, "Bob")),
      "RemoteGameBegan" => await Send(new GameState.RemoteGameBegan.Action(lobby),
        new Expected("Rolling", Bob, 1, Bob, newNames, Claims: false)),
      "RemotePlayerJoined" => await Send(new GameState.RemotePlayerJoined.Action(lobby),
        new Expected("Rolling", Bob, 1, Bob, newNames, Claims: false)),
      "RestoreGameState" => await Restore(table,
        new Expected("Finished", Bob, 4, Bob, newNames, newScores, true, "Bob")),
      "PassTurn" => await Command(s => s.PassTurnAsync(It.IsAny<int>(), It.IsAny<int>()), passed,
        new GameState.PassTurn.Action(), new Expected("Finished", Bob, 4, null, newNames, newScores, true, "Bob")),
      "BeginGame" => await Command(s => s.BeginGameAsync(It.IsAny<int>(), It.IsAny<int>()), lobby,
        new GameState.BeginGame.Action(), new Expected("Rolling", Bob, 1, Bob, newNames, Claims: false)),
      "JoinPlayer" => await Command(s => s.JoinPlayerAsync(It.IsAny<int>(), It.IsAny<string>()),
        new JoinPlayerResponse(Carol, CurrentPlayerId: Bob, HostPlayerId: Bob, Stage: "Rolling", Roster: NewRoster, Version: 9),
        new GameState.JoinPlayer.Action(new PlayerName("Carol")), new Expected("Rolling", Bob, 1, Bob, newNames, Claims: false)),
      _ => throw new ArgumentOutOfRangeException(nameof(handler)),
    };

    State.AppliedVersion.Should().Be(9, "the view now shows the v9 payload");
    State.ClaimedVersion.Should().Be(expected.Claims ? 9 : 5,
      expected.Claims ? "the payload carries the whole shared view and is newer" : "a partial payload never claims its version");
    State.GameStage.Should().Be(expected.Stage, "stage");
    State.CurrentPlayerId.Should().Be(expected.CurrentPlayerId, "current player");
    if (handler != "JoinPlayer") State.TurnNumber.Should().Be(expected.TurnNumber, "turn number"); // a join carries none
    if (expected.HostPlayerId is { } host) State.HostPlayerId.Should().Be(host, "host");
    State.Roster.Select(p => p.Name).Should().Equal(expected.Names, "roster");
    State.Scoreboard.Select(p => p.Name).Should().Equal(expected.Names, "scoreboard");
    if (expected.Scores is { } scores) State.Scoreboard.Select(p => p.Score).Should().Equal(scores, "scores");
    if (expected.HasWinner) State.WinnerName.Should().Be(expected.Winner, "winner");
    if (expected.Table is { } center) State.DiceInPlay.Select(d => (int)d.Value).Should().Equal(center, "the spectator's table");

    if (expected.Claims) return;
    // Nothing was claimed, so the full payload at the same version still applies — winner included.
    await Sender.Send(new GameState.RemotePlayerAbandoned.Action(new PlayerAbandonedResponse(
      Game, Alice, "Alice", "Finished", Bob, NewScores, BobWon, TurnNumber: 4, Version: 9)));
    State.ClaimedVersion.Should().Be(9);
    State.WinnerName.Should().Be("Bob");
    State.Scoreboard.Select(p => p.Score).Should().Equal(newScores);
  }

  private async Task<Expected> Send(BlazorState.IAction action, Expected expected)
  {
    await Sender.Send(action);
    return expected;
  }

  private async Task<Expected> Restore(GameStateResponse snapshot, Expected expected)
  {
    await RestoreAs(Carol, "Carol", snapshot);
    return expected;
  }

  private async Task<Expected> Command<T>(System.Linq.Expressions.Expression<Func<HotDice.Ui.Services.IGameService, Task<T>>> call,
    T response, BlazorState.IAction action, Expected expected)
  {
    Mock.Get(GameService).Setup(call).ReturnsAsync(response);
    await Sender.Send(action);
    return expected;
  }
}
