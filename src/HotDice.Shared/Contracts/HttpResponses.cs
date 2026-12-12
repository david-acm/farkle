namespace HotDice.Contracts;

public static class HttpResponses
{
  // #277 — ack for an accepted feedback submission (echoes the session id it was filed under).
  public record SubmitFeedbackResponse(string SessionId);

  public record JoinPlayerResponse(
    int Id,
    int CurrentPlayerId,
    int HostPlayerId = 0,
    string Stage = "",
    IReadOnlyList<LobbyPlayer>? Roster = null,
    // #422 — the game stream's version this payload was built from (GameState.Version, stamped by
    // Marten): the client applies a snapshot only if it is newer than the one it already shows, so
    // arrival order no longer matters. 0 means unknown (a server built before #422).
    long Version = 0);

  public record LobbyPlayer(int PlayerId, string Name, string Color = "");

  public record LobbyStateResponse(
    int GameId,
    string Stage,
    IReadOnlyList<LobbyPlayer> Roster,
    int HostPlayerId,
    int CurrentPlayerId,
    // #244 — server-assigned turn ordinal (0 in the lobby, 1 once play begins); telemetry entity key.
    int TurnNumber = 0,
    // #422 — the game stream's version this payload was built from (GameState.Version, stamped by
    // Marten): the client applies a snapshot only if it is newer than the one it already shows, so
    // arrival order no longer matters. 0 means unknown (a server built before #422).
    long Version = 0);

  public record PlayerScore(int PlayerId, string Name, int Score, string Color = "");
  
  public record KeepDiceResponse(int Id, int TurnScore, long Version = 0); // #422

  // #159 — the in-turn player's current transient set-aside selection after the change.
  public record SetAsideResponse(int Id, IReadOnlyList<int> DiceSetAside, long Version = 0); // #422
  
  public record RollDiceResponse(int Id, int[] DiceValues, long Version = 0); // #422
  
  public record StartGameResponse(int Id, long Version = 0); // #422

  public record PassTurnResponse(int GameId, int PlayerId, int NewScore, WinnerResponse? Winner, int CurrentPlayerId = 0, IReadOnlyList<PlayerScore>? Scoreboard = null, int TurnNumber = 0,
    long Version = 0); // #422 — see GameStateResponse.Version

  public record WinnerResponse(int PlayerId, string Name, int Score);

  // #392 — the game after a player abandoned it: the HTTP response to the leaver and the payload of
  // the "PlayerAbandoned" broadcast to everyone else. PlayerId/PlayerName identify who left; the
  // rest is the table as it now stands (the scoreboard no longer lists them). Winner is set when
  // the departure ended the game — the last opponent of a two-player game wins on the spot.
  public record PlayerAbandonedResponse(
    int GameId,
    int PlayerId,
    string PlayerName,
    string Stage,
    int CurrentPlayerId,
    IReadOnlyList<PlayerScore> Scoreboard,
    WinnerResponse? Winner,
    int TurnNumber = 0,
    long Version = 0); // #422 — see GameStateResponse.Version

  // #391 — one finished game in the history list: players are ordered highest score first, so
  // TopScore is Players[0].Score. WinnerPlayerId points into Players and is null for a game that
  // finished without a winner. (A scalar, not a nullable WinnerResponse: OpenAPI emits a nullable
  // object as a oneOf with null, which the Kiota client deserializes as empty.)
  public record GameHistoryEntry(
    int GameId,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    IReadOnlyList<PlayerScore> Players,
    int? WinnerPlayerId,
    int TopScore);

  // #391 — a page of finished games, newest first.
  public record GameHistoryResponse(int Page, int PageSize, int TotalCount, IReadOnlyList<GameHistoryEntry> Games);

  // Full game-state snapshot for restoring a player's view on refresh / reconnect.
  // Identity-free: "who am I" is supplied client-side (sessionStorage), not by the server.
  public record GameStateResponse(
    int GameId,
    string Stage,
    int CurrentPlayerId,
    int HostPlayerId,
    int TurnScore,
    IReadOnlyList<PlayerScore> Scoreboard,
    WinnerResponse? Winner,
    IReadOnlyList<int> TableCenter,
    IReadOnlyList<int> DiceKept,
    // #159 — the in-turn player's transient set-aside selection (overlays TableCenter),
    // so spectators can render the live keep selection and a refresh restores it.
    IReadOnlyList<int> DiceSetAside,
    // #244 — server-assigned turn ordinal; telemetry entity key carried to spectators on broadcasts.
    int TurnNumber = 0,
    // #422 — the game stream's version this payload was built from (GameState.Version, stamped by
    // Marten): the client applies a snapshot only if it is newer than the one it already shows, so
    // arrival order no longer matters. 0 means unknown (a server built before #422).
    long Version = 0);
}
