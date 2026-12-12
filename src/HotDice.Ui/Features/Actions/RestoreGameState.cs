using BlazorState;
using HotDice.SharedKernel.Turns;
using HotDice.Ui.Pages.Game.Components;
using HotDice.Ui.Services;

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

    public class Handler(IStore store, IGameService service, IUiTelemetry telemetry) : ActionHandler<Action>(store)
    {
      private GameState State => Store.GetState<GameState>();

      // #417 — how many times a read may be overtaken by a broadcast before the resync gives up.
      internal const int MaxReads = 3;

      public override async Task Handle(Action action, CancellationToken aCancellationToken)
      {
        var snapshot = await ReadNotOvertakenAsync();
        if (snapshot is null) return; // game gone (or broadcasts are live) — leave state as it is

        var before = action.IsResync ? Shared(State) : null;

        State.GameId          = new GameId(snapshot.GameId);
        State.PlayerId        = new PlayerId(action.PlayerId);
        State.PlayerName      = new PlayerName(action.PlayerName);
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
        var myTurn = snapshot.CurrentPlayerId == action.PlayerId;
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
        State.DiceInPlay = myTurn
          ? snapshot.TableCenter
              .Select((v, i) => DiceInfo.Unselected(i, DieValue.FromValue(v)))
              .ToList()
          : [];

        if (before is not null)
          await TrackResyncAsync(before, Shared(State));
      }

      // #417 — the resync runs while this client is already in the game group, so a broadcast can be
      // applied while the GET is in flight. The server read may predate that broadcast (Bob's resync
      // reads the lobby, Alice begins, GameBegan lands, then the lobby snapshot arrives), and applying
      // it would put the player back in the lobby, or off their turn, with nothing left to correct it.
      // So when a broadcast landed during the read, read again: the new read starts after that
      // broadcast was sent, so it is at least as new. If broadcasts keep overtaking every read they
      // are clearly flowing, and they are what keeps the view current: keep it and stop.
      private async Task<HotDice.Contracts.HttpResponses.GameStateResponse?> ReadNotOvertakenAsync()
      {
        for (var read = 0; read < MaxReads; read++)
        {
          var seen     = State.BroadcastsReceived;
          var snapshot = await service.GetGameStateAsync(State.GameId);
          if (snapshot is null || State.BroadcastsReceived == seen) return snapshot;
        }
        return null;
      }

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
