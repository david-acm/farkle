using HotDice.Domain.GameAggregate;
using HotDice.Features.AbandonGame;
using HotDice.SharedKernel.Turns;
using FluentAssertions;
using static HotDice.Domain.GameAggregate.GameEvents;

namespace HotDice.Tests.Features.AbandonGame;

// #392 — pure (command, state) → events for the AbandonGame slice.
public class AbandonGameDeciderShould
{
  private static object[] Lobby(int players) =>
  [
    new V1.GameStarted(1),
    .. Enumerable.Range(1, players)
      .Select(id => (object)new V2.PlayerJoined(id, $"Player{id}", PlayerColors.For(id)))
  ];

  // A game in play with player 1 in turn, ready to roll.
  private static GameState InPlay(int players, params object[] then) =>
    GameState.Fold([.. Lobby(players), new V1.GamePlayStarted(1), .. then]);

  [Fact]
  public void RecordTheDepartureAndLetTheOthersContinue_WithThreeOrMorePlayers()
  {
    var events = AbandonGameDecider.Decide(new AbandonGameCommand(1, 2), InPlay(players: 3));

    events.Should().ContainSingle()
      .Which.Should().BeEquivalentTo(new V1.PlayerAbandoned(1, 2));
  }

  [Fact]
  public void DeclareTheOpponentTheWinner_InATwoPlayerGame()
  {
    // Player 1 banked 300 on an earlier turn; player 2 is now in turn and player 1 walks away.
    var state = InPlay(players: 2,
      new V2.DiceRolled(1, [1, 1, 1, 2, 3, 4], new Score(0), GameStage.Keeping),
      new V2.DiceKept(1, [1, 1, 1], [2, 3, 4], 300, GameStage.Rolling));
    state = GameState.Fold(state, [new V1.TurnPassed(1, [state.Players[1], state.Players[0]], 300)]);

    var events = AbandonGameDecider.Decide(new AbandonGameCommand(1, 2), state).ToList();

    events.Should().HaveCount(2);
    events[0].Should().BeEquivalentTo(new V1.PlayerAbandoned(1, 2));
    events[1].Should().BeEquivalentTo(new V1.GameWon(1, 300)); // the remaining player, at their banked score
  }

  [Fact]
  public void LetTheInTurnPlayerAbandonMidTurn()
  {
    // Player 1 is mid-turn (has rolled and kept) when they leave a three-player game.
    var midTurn = InPlay(players: 3,
      new V2.DiceRolled(1, [1, 5, 2, 3, 4, 6], new Score(0), GameStage.Keeping),
      new V2.DiceKept(1, [1], [5, 2, 3, 4, 6], 100, GameStage.Rolling));

    var events = AbandonGameDecider.Decide(new AbandonGameCommand(1, 1), midTurn);

    // Just the departure — no TurnPassed (nothing is banked) and no win with two players left.
    events.Should().ContainSingle()
      .Which.Should().BeEquivalentTo(new V1.PlayerAbandoned(1, 1));
  }

  [Fact]
  public void RejectASecondAbandonByTheSamePlayer()
  {
    var state = InPlay(players: 3);
    var afterFirst = GameState.Fold(state, AbandonGameDecider.Decide(new AbandonGameCommand(1, 2), state));

    var events = AbandonGameDecider.Decide(new AbandonGameCommand(1, 2), afterFirst);

    events.Should().ContainSingle().Which.Should().BeEquivalentTo(new V1.PlayerNotInGame(2));
    events.Single().Should().BeAssignableTo<IErrorEvent>();
  }

  [Fact]
  public void RejectAPlayerWhoNeverJoined()
  {
    var events = AbandonGameDecider.Decide(new AbandonGameCommand(1, 9), InPlay(players: 2));

    events.Should().ContainSingle().Which.Should().BeEquivalentTo(new V1.PlayerNotInGame(9));
  }

  [Fact]
  public void RejectAbandoningInTheLobby()
  {
    // Lobby ids are assigned as roster size + 1, so removing a lobby player would hand the next
    // joiner an id that is already taken — abandoning is a mid-game action only.
    var lobby = GameState.Fold(Lobby(players: 2));

    var events = AbandonGameDecider.Decide(new AbandonGameCommand(1, 2), lobby);

    events.Should().ContainSingle()
      .Which.Should().BeEquivalentTo(new V1.GameNotInPlay(GameStage.WaitingForPlayers));
    events.Single().Should().BeAssignableTo<IErrorEvent>();
  }

  [Fact]
  public void RejectAbandoningAFinishedGame()
  {
    var finished = InPlay(players: 2, new V1.GameWon(1, 5000));

    var events = AbandonGameDecider.Decide(new AbandonGameCommand(1, 2), finished);

    events.Should().ContainSingle()
      .Which.Should().BeEquivalentTo(new V1.GameNotInPlay(GameStage.Finished));
  }

  [Fact]
  public void EndASoloGameWithoutAWinner()
  {
    var events = AbandonGameDecider.Decide(new AbandonGameCommand(1, 1), InPlay(players: 1));

    // Nobody is left to win; the fold closes the game (see PlayerAbandonedShould).
    events.Should().ContainSingle()
      .Which.Should().BeEquivalentTo(new V1.PlayerAbandoned(1, 1));
  }

  [Fact]
  public void NotMarkTheDepartureAsAnError()
  {
    typeof(V1.PlayerAbandoned).Should().NotBeAssignableTo<IErrorEvent>();
  }
}
