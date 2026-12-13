using BlazorState;
using HotDice.Ui.Telemetry;
using HotDice.Ui.Services;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.Ui.Features;

public partial class GameState
{
  public static class JoinPlayer
  {
    public record Action(PlayerName PlayerName) : IAction, IServerCommandIntent;

    public class Handler(IStore store, IGameService service, ILogger<Handler> logger)
      : ActionHandler<Action>(store)
    {
      private HotDice.Ui.Features.GameState State => Store.GetState<HotDice.Ui.Features.GameState>();

      public override async Task Handle(Action action, CancellationToken aCancellationToken)
      {
        JoinPlayerResponse response;
        try
        {
          response = await service.JoinPlayerAsync(State.GameId, action.PlayerName);
        }
        catch (Exception ex)
        {
          // Handled here, not by the caller: BlazorState's clone-state pipeline swallows a handler's
          // exception (and rolls the state back), so the page would never learn the join failed.
          logger.LogWarning(ex, "JoinPlayer rejected for game {GameId}", State.GameId.Value);
          State.ShowError    = true;
          State.ErrorMessage = FailureMessage(ex);
          return;
        }

        State.PlayerId        = new PlayerId(response.Id);
        State.PlayerName      = action.PlayerName;
        // #422 — the seat is this player's either way; the lobby view only if nothing newer landed.
        var view = SharedView.Of(response);
        if (!State.ShouldApply(response.Version, view.IsComplete)) return; // #433
        State.ApplySharedView(view);
        // A join answered before any roster is known seeds the scoreboard with this player alone.
        if (State.Scoreboard.Count == 0)
          State.Scoreboard = [new PlayerStanding(response.Id, action.PlayerName.Value, 0)];
      }
    }

    // The server's only rule-based rejection of a join is GameAlreadyInPlay (a 400): the lobby closed
    // when the host began the game. Anything else is a transport/server failure worth a retry.
    internal static string FailureMessage(Exception ex) =>
      ex is Microsoft.Kiota.Abstractions.ApiException { ResponseStatusCode: 400 }
        ? "This game has already started, so it can't take new players."
        : "Couldn't join the game. Please try again.";
  }
}
