using BlazorState;
using HotDice.Ui.Telemetry;
using HotDice.Ui.Services;

namespace HotDice.Ui.Features;

public partial class GameState
{
  public class KeepDice
  {
    public record Action() : IAction, IServerCommandIntent;

    public class Handler(IStore store, IGameService service) : ActionHandler<Action>(store)
    {
      private GameState State => Store.GetState<HotDice.Ui.Features.GameState>();

      public override async Task Handle(Action action, CancellationToken aCancellationToken)
      {
        var response = await service.KeepDiceAsync(State.GameId, State.PlayerId, State.DiceSetAside);
        // #409 — count what this turn has kept, so the shared policy can tell whether leftover
        // dice of the same roll are still keepable (not after a hot-dice keep of every die).
        State.DiceKeptThisTurn += State.DiceInPlay.RemoveAll(d => d.IsSelected);

        State.TurnScore = new(response.TurnScore);

        // #286 — after keeping, the player may roll the remaining dice again (or pass); the
        // staged selection is consumed, so Keep goes disabled until a new scoring selection —
        // which (#409) may be a leftover scoring die of the same roll.
        State.PlayStage        = HotDice.SharedKernel.Turns.GameStage.Rolling;
        State.HasActedThisTurn = true;
      }
    }
  }
}
