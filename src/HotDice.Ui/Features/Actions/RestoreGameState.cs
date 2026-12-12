using BlazorState;
using HotDice.SharedKernel.Turns;
using HotDice.Ui.Pages.Game.Components;
using HotDice.Client.Realtime;
using HotDice.Ui.Services;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.Ui.Features;

public partial class GameState
{
  // Restores the full game view after a page refresh / reconnect.
  // Identity (playerId, name) comes from the browser session (the server snapshot is
  // identity-free); the rest comes from GET /api/games/{id}. If the game no longer
  // exists the service returns null and state is left untouched (HasJoined stays false),
  // which the page uses to fall back to the join form and clear the stale session.
  public static class RestoreGameState
  {
    // IsResync marks the reconcile after (re)joining the hub (#236) as opposed to a page restore:
    // only a resync can recover a missed broadcast, so only it is measured (#242).
    public record Action(int PlayerId, string PlayerName, bool IsResync = false) : IAction;

    public class Handler(IStore store, IGameService service, IUiTelemetry telemetry, SerialSnapshotReads<int, GameStateResponse?> reads)
      : ActionHandler<Action>(store)
    {
      private GameState State => Store.GetState<GameState>();

      public override async Task Handle(Action action, CancellationToken aCancellationToken)
      {
        // #422 — one read at a time: a restore triggered while another is in flight (page load, hub
        // connect, reconnect, app resume) waits for it and shares one follow-up read.
        var gameId   = State.GameId.Value;
        var snapshot = await reads.ReadAsync(gameId, () => service.GetGameStateAsync(gameId));
        if (snapshot is null) return; // game gone — leave state as it is
        // The player opened another game while this read was in flight: it is not this view's.
        if (State.GameId.Value != 0 && snapshot.GameId != State.GameId.Value) return;

        var before = action.IsResync ? Shared(State) : null;

        State.GameId     = new GameId(snapshot.GameId);
        State.PlayerId   = new PlayerId(action.PlayerId);
        State.PlayerName = new PlayerName(action.PlayerName);

        // #422 — the read may predate a broadcast (or another restore) the store already applied
        // while it was in flight, or since. The identity above is this client's own; the game view
        // is applied only if this snapshot is newer than the one the store shows.
        if (State.ShouldApply(snapshot.Version))
          Apply(snapshot, action.PlayerId);

        if (before is not null)
          await TrackResyncAsync(before, Shared(State));
      }

      private void Apply(GameStateResponse snapshot, int playerId)
      {
        State.CurrentPlayerId = snapshot.CurrentPlayerId;
        State.TurnNumber      = snapshot.TurnNumber; // #244
        State.GameStage       = snapshot.Stage;
        State.HostPlayerId    = snapshot.HostPlayerId;
        State.WinnerName      = snapshot.Winner?.Name;

        var standings = snapshot.Scoreboard
          .Select(p => new PlayerStanding(p.PlayerId, p.Name, p.Score, p.Color))
          .ToList();
        // Never wipe a known roster to empty: the read model is eventually consistent, so a
        // reconcile right after joining (#236) can read a view that exists but hasn't projected
        // the just-joined player yet. Keep what we have; the PlayerJoined broadcast fills it in.
        if (standings.Count > 0)
        {
          State.Scoreboard = standings;
          State.Roster     = standings;
        }

        // Dice and the in-progress turn score belong to the player whose turn it is.
        // In live play other players never see the active player's dice, so a restoring
        // non-active player gets an empty board — matching what they'd otherwise see.
        var myTurn = snapshot.CurrentPlayerId == playerId;
        State.TurnScore = new TurnScore(myTurn ? snapshot.TurnScore : 0);

        // #286 — restore the local play-stage gating from the snapshot's stage. "Has acted this
        // turn" isn't carried explicitly, so infer it: mid-keep (Keeping) always follows a roll,
        // and any banked turn score / kept dice means the player has already rolled or kept.
        State.PlayStage = ParseStage(snapshot.Stage);
        State.HasActedThisTurn = myTurn &&
          (State.PlayStage == HotDice.SharedKernel.Turns.GameStage.Keeping
           || snapshot.TurnScore > 0
           || snapshot.DiceKept.Count > 0);
        // #409 — with the stage and has-acted flag, lets the shared policy tell a leftover of the
        // current roll from the previous player's dice or a hot-dice echo on the restored table.
        State.DiceKeptThisTurn = myTurn ? snapshot.DiceKept.Count : 0;

        // #422 — the in-turn player's tap selection is local: when their board still holds the
        // dice on the server's table (the same roll), keep it, selection and all, rather than
        // reset every die to unselected.
        if (myTurn && SameDice(State.DiceInPlay, snapshot.TableCenter)) return;
        State.DiceInPlay = myTurn
          ? snapshot.TableCenter
              .Select((v, i) => DiceInfo.Unselected(i, DieValue.FromValue(v)))
              .ToList()
          : [];
      }

      private static bool SameDice(IEnumerable<DiceInfo> board, IReadOnlyList<int> table) =>
        board.Select(d => (int)d.Value).Order().SequenceEqual(table.Order());

      // #242 — missed-broadcast recovery. The parts of the view every player shares and only a
      // broadcast changes; if the server snapshot moved any of them, this client had missed a
      // broadcast and the resync healed it. Dice and turn score are left out: a spectator's are
      // reset by every restore, so they would always look "recovered". The stage is reduced to lobby
      // vs. play: the client keeps GameStage current only for that, never for Rolling ↔ Keeping.
      private static IReadOnlyDictionary<string, string> Shared(GameState s) => new Dictionary<string, string>
      {
        ["phase"]         = s.IsInLobby ? "lobby" : "play",
        ["currentPlayer"] = s.CurrentPlayerId.ToString(),
        ["turn"]          = s.TurnNumber.ToString(),
        ["roster"]        = s.Roster.Count.ToString(),
        ["winner"]        = s.WinnerName is null ? "" : "set",
      };

      private Task TrackResyncAsync(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after)
      {
        var drift = before.Keys.Where(k => before[k] != after[k]).ToList();
        return telemetry.TrackIntentAsync("Realtime.Resynced", new Dictionary<string, string?>
        {
          ["GameId"]    = State.GameId.Value.ToString(),
          ["PlayerId"]  = State.PlayerId.Value.ToString(),
          ["recovered"] = drift.Count > 0 ? "true" : "false",
          ["drift"]     = string.Join(",", drift),
        });
      }
    }
  }
}
