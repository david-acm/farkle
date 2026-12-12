using HotDice.Domain;
using HotDice.Domain.GameAggregate;
using HotDice.SharedKernel.Turns;

namespace HotDice.Features.JoinPlayer;

// Pure decision for the JoinPlayer slice. The next player id is derived from the current roster
// size; colour comes from the deterministic PlayerColors palette. Validation-as-events: joining
// before the lobby is open returns GameHasNotStarted; once the host has begun the game the lobby is
// closed for good, so joining mid-play or after the game ended returns GameAlreadyInPlay.
internal static class JoinPlayerDecider
{
  public static IEnumerable<object> Decide(JoinPlayerCommand command, GameState state)
  {
    if (state.GameStage == GameStage.None)
      return [new GameHasNotStarted(state.GameStage)];

    var lobbyOpen = new GameIsWaitingForPlayers(state).IsSatisfied();
    if (!lobbyOpen.IsValid)
      return [lobbyOpen.FailedValidationEvent];

    var newId = state.Players.Length + 1;
    return [new GameEvents.V2.PlayerJoined(newId, command.Name, PlayerColors.For(newId))];
  }
}
