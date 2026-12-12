using BlazorState;
using HotDice.Ui.Telemetry;
using HotDice.Ui.Services;

namespace HotDice.Ui.Features;

public partial class GameState
{
  public class PassTurn
  {
    public record Action : IAction, IServerCommandIntent;

    public class Handler(IStore store, IGameService service) : ActionHandler<Action>(store)
    {
      private GameState State => Store.GetState<GameState>();

      public override async Task Handle(Action action, CancellationToken aCancellationToken)
      {
        var response = await service.PassTurnAsync(State.GameId, State.PlayerId);
        // #422 — a broadcast newer than this pass (someone left right after it) may have landed
        // while the request was in flight; it already shows the turn this pass moved to.
        if (!State.ShouldApply(response.Version)) return;

        State.CurrentPlayerId = response.CurrentPlayerId;
        State.TurnNumber = response.TurnNumber; // #244
        State.Scoreboard = (response.Scoreboard ?? [])
          .Select(p => new PlayerStanding(p.PlayerId, p.Name, p.Score, p.Color))
          .ToList();
        State.WinnerName = response.Winner?.Name;
        // Reset dice and turn score for the next turn.
        State.DiceInPlay.Clear();
        State.TurnScore = new(0);
        // #286 — a fresh turn starts awaiting a roll with nothing committed yet.
        State.PlayStage        = HotDice.SharedKernel.Turns.GameStage.Rolling;
        State.HasActedThisTurn = false;
        State.DiceKeptThisTurn = 0;
      }
    }
  }
}
