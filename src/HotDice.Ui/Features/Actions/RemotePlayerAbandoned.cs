using BlazorState;
using HotDice.Ui.Telemetry;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.Ui.Features;

public partial class GameState
{
  // #392 — applies a "PlayerAbandoned" broadcast: another player left the game this client is in.
  public static class RemotePlayerAbandoned
  {
    public record Action(PlayerAbandonedResponse Payload, string? CausedByOperationId = null)
      : IAction, ICausedByBroadcast;

    public class Handler(IStore store) : ActionHandler<Action>(store)
    {
      private GameState State => Store.GetState<GameState>();

      public override Task Handle(Action action, CancellationToken aCancellationToken)
      {
        var p = action.Payload;

        // Not (or no longer) seated in that game — e.g. the echo of this client's own departure
        // arriving after the store was reset. Applying it would repopulate a game we already left.
        if (!State.HasJoined || State.GameId.Value != p.GameId)
          return Task.CompletedTask;
        if (!State.ShouldApply(p.Version)) return Task.CompletedTask; // #422 — older than the view

        var turnMoved = State.CurrentPlayerId != p.CurrentPlayerId;

        State.CurrentPlayerId = p.CurrentPlayerId;
        State.TurnNumber      = p.TurnNumber; // #244
        State.Scoreboard      = p.Scoreboard
          .Select(s => new PlayerStanding(s.PlayerId, s.Name, s.Score, s.Color))
          .ToList();
        State.Roster          = State.Scoreboard;
        State.WinnerName      = p.Winner?.Name;

        // A waiting player leaving does not touch the turn in flight. Only when the in-turn player
        // left does the turn move on: clear their dice and start a fresh awaiting-roll turn.
        if (turnMoved)
        {
          State.DiceInPlay.Clear();
          State.TurnScore        = new(0);
          State.PlayStage        = HotDice.SharedKernel.Turns.GameStage.Rolling;
          State.HasActedThisTurn = false;
          State.DiceKeptThisTurn = 0;
        }

        return Task.CompletedTask;
      }
    }
  }
}
