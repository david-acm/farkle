using BlazorState;
using HotDice.Ui.Telemetry;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.Ui.Features;

public partial class GameState
{
  public static class RemotePlayerJoined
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
        return Task.CompletedTask;
      }
    }
  }
}
