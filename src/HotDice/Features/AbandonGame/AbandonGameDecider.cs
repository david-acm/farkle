using HotDice.Domain;
using HotDice.Domain.GameAggregate;

namespace HotDice.Features.AbandonGame;

// Pure decision for the AbandonGame slice (#392): a seated player leaves a game in play. The
// departure itself is one event — GameState's fold takes the player out of the rotation and, if it
// was their turn, hands it to the next player. The one rule that needs a second event lives here:
// when the leaver's only opponent is left alone, that opponent wins immediately.
internal static class AbandonGameDecider
{
  public static IEnumerable<object> Decide(AbandonGameCommand command, GameState state)
  {
    var result = new PlayerIsInGame(state, command.PlayerId)
      .And(new GameIsInPlay(state))
      .IsSatisfied();

    if (!result.IsValid)
      return [result.FailedValidationEvent];

    var events = new List<object>
    {
      new GameEvents.V1.PlayerAbandoned(command.GameId, command.PlayerId)
    };

    if (state.Players.Length == 2)
    {
      var opponent = state.Players.Single(p => p.Id != command.PlayerId);
      events.Add(new GameEvents.V1.GameWon(opponent.Id, state.GameScoreFor(opponent.Id)));
    }

    return events;
  }
}
