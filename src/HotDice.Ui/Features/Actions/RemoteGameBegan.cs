using BlazorState;
using HotDice.Ui.Telemetry;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.Ui.Features;

public partial class GameState
{
  public static class RemoteGameBegan
  {
    public record Action(LobbyStateResponse Payload, string? CausedByOperationId = null)
      : IAction, ICausedByBroadcast;

    public class Handler(IStore store) : ActionHandler<Action>(store)
    {
      private GameState State => Store.GetState<GameState>();

      public override Task Handle(Action action, CancellationToken aCancellationToken)
      {
        var p = action.Payload;
        var view = SharedView.Of(p);
        if (!State.ShouldApply(p.Version, view.IsComplete)) return Task.CompletedTask; // #422/#433
        State.ApplySharedView(view);
        // Play begins with the first player awaiting a roll, nothing committed yet — the same reset
        // the host's own BeginGame response makes, which the guard drops when this broadcast of the
        // same version beat it (#422).
        State.PlayStage        = HotDice.SharedKernel.Turns.GameStage.Rolling;
        State.HasActedThisTurn = false;
        State.DiceKeptThisTurn = 0;
        return Task.CompletedTask;
      }
    }
  }
}
