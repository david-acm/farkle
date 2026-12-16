using static HotDice.Contracts.HttpResponses;

namespace HotDice.Ui.Features;

public partial class GameState
{
  // #433 — the part of the view every player shares, as one server payload states it. A handler that
  // passes ShouldApply(N) records version N, and every other payload at N is then dropped; since
  // GameNotifier re-reads the LATEST snapshot per broadcast, any payload may be the only one this
  // client applies at the version that, say, ended the game. So whatever a handler claims a version
  // with, it applies all of this through ApplySharedView — never a hand-picked subset.
  //
  // A field a payload type does not carry is null and leaves the store's value alone: a pass carries
  // no host (it only matters in the lobby) and a join carries no turn number. A lobby-shaped payload
  // (join / begin) carries neither scores nor a winner nor a table: in the lobby there are none, so it
  // is complete there; past the lobby (a begin, or a late re-read) it is partial — it applies what it
  // carries, keeps the store's scores and winner, and must not claim its version (IsComplete).
  internal sealed record SharedView(
    string? Stage,
    int CurrentPlayerId,
    int? TurnNumber,
    int? HostPlayerId,
    IReadOnlyList<PlayerStanding> Standings,
    bool HasScores,
    bool HasWinner,
    string? WinnerName)
  {
    // Whether this payload is the whole shared view at its version — the only kind that may claim it.
    public bool IsComplete => HasScores && HasWinner;

    public static SharedView Of(GameStateResponse p) =>
      new(p.Stage, p.CurrentPlayerId, p.TurnNumber, p.HostPlayerId, StandingsOf(p.Scoreboard), true, true, p.Winner?.Name);

    // A pass ends in a fresh turn, or in a finished game when it produced a winner.
    public static SharedView Of(PassTurnResponse p) =>
      new(p.Winner is null ? nameof(SharedKernel.Turns.GameStage.Rolling) : nameof(SharedKernel.Turns.GameStage.Finished),
        p.CurrentPlayerId, p.TurnNumber, null, StandingsOf(p.Scoreboard), true, true, p.Winner?.Name);

    public static SharedView Of(PlayerAbandonedResponse p) =>
      new(p.Stage, p.CurrentPlayerId, p.TurnNumber, null, StandingsOf(p.Scoreboard), true, true, p.Winner?.Name);

    public static SharedView Of(LobbyStateResponse p) =>
      new(p.Stage, p.CurrentPlayerId, p.TurnNumber, p.HostPlayerId, StandingsOf(p.Roster), InLobby(p.Stage), InLobby(p.Stage), null);

    public static SharedView Of(JoinPlayerResponse p) =>
      new(p.Stage, p.CurrentPlayerId, null, p.HostPlayerId, StandingsOf(p.Roster), InLobby(p.Stage), InLobby(p.Stage), null);

    private static bool InLobby(string stage) => stage == nameof(SharedKernel.Turns.GameStage.WaitingForPlayers);

    private static List<PlayerStanding> StandingsOf(IEnumerable<PlayerScore>? scores) =>
      (scores ?? []).Select(s => new PlayerStanding(s.PlayerId, s.Name, s.Score, s.Color)).ToList();

    private static List<PlayerStanding> StandingsOf(IEnumerable<LobbyPlayer>? roster) =>
      (roster ?? []).Select(p => new PlayerStanding(p.PlayerId, p.Name, 0, p.Color)).ToList();
  }

  // Applies a payload's shared view. Call it only after ShouldApply passed for that payload. The
  // in-turn player's dice, selection and turn score are not part of it (see the handlers).
  internal void ApplySharedView(SharedView view)
  {
    if (view.Stage is { Length: > 0 } stage) GameStage = stage;
    CurrentPlayerId = view.CurrentPlayerId;
    if (view.TurnNumber is { } turn) TurnNumber = turn; // #244
    if (view.HostPlayerId is { } host) HostPlayerId = host;
    if (view.HasWinner) WinnerName = view.WinnerName;

    // Never wipe a known roster to empty: a restore right after joining (#236) can read a view that
    // hasn't got the just-joined player yet; the PlayerJoined broadcast fills it in.
    if (view.Standings.Count == 0) return;
    var standings = view.HasScores
      ? view.Standings
      : view.Standings
          .Select(p => p with { Score = Scoreboard.FirstOrDefault(s => s.PlayerId == p.PlayerId)?.Score ?? 0 })
          .ToList();
    Scoreboard = standings;
    Roster     = standings;
  }
}
