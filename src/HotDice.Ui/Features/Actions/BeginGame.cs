using BlazorState;
using HotDice.Ui.Telemetry;
using HotDice.Ui.Services;

namespace HotDice.Ui.Features;

public partial class GameState
{
  public static class BeginGame
  {
    public record Action : IAction, IServerCommandIntent;

    public class Handler(IStore store, IGameService service) : ActionHandler<Action>(store)
    {
      private GameState State => Store.GetState<GameState>();

      public override async Task Handle(Action action, CancellationToken aCancellationToken)
      {
        // Only the host can begin; the button is hidden for everyone else.
        var lobby = await service.BeginGameAsync(State.GameId, State.PlayerId);
        var view = SharedView.Of(lobby);
        if (!State.ShouldApply(lobby.Version, view.IsComplete)) return; // #422/#433 — a newer broadcast already landed

        State.ApplySharedView(view);
        // #286 — play begins with the first player awaiting a roll, nothing committed yet.
        State.PlayStage        = HotDice.SharedKernel.Turns.GameStage.Rolling;
        State.HasActedThisTurn = false;
        State.DiceKeptThisTurn = 0;
      }
    }
  }
}
