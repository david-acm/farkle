using BlazorState;
using HotDice.Ui.Services;
using HotDice.Ui.Telemetry;

namespace HotDice.Ui.Features;

public partial class GameState
{
  // #392 — the local player abandons the game they are in. Once the server has taken them out of
  // the game the store is reset (as LeaveGame does), so nothing of the departed seat lingers. If the
  // call throws, the store is left as it was (BlazorState rolls a failed action back and does not
  // rethrow), so callers detect failure by the player still being joined.
  public static class AbandonGame
  {
    public record Action : IAction, IServerCommandIntent;

    public class Handler(IStore store, IGameService service) : ActionHandler<Action>(store)
    {
      private GameState State => Store.GetState<GameState>();

      public override async Task Handle(Action action, CancellationToken aCancellationToken)
      {
        await service.AbandonGameAsync(State.GameId, State.PlayerId);
        State.Initialize();
      }
    }
  }
}
