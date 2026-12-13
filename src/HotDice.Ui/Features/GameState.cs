using BlazorState;
using HotDice.SharedKernel.Scoring;
using HotDice.SharedKernel.Turns;
using HotDice.Ui.Pages.Game.Components;
// The class already has a `string GameStage` lobby property, which would shadow the shared
// GameStage enum type in expression context — alias the enum so we can still name its members.
using GameStageEnum = HotDice.SharedKernel.Turns.GameStage;

namespace HotDice.Ui.Features;

public partial class GameState : State<GameState>
{
  public GameId     GameId          { get; private set; } = new GameId(0);
  public PlayerId   PlayerId        { get; private set; } = new PlayerId(0);
  public PlayerName PlayerName      { get; private set; } = new(string.Empty);
  public bool       HasJoined       => !string.IsNullOrEmpty(PlayerName.Value);
  public TurnScore  TurnScore       { get; private set; } = new(0);
  // #244 — server-assigned turn ordinal, carried for telemetry (a turn entity key). Updated from
  // the DTOs on turn-boundary events (begin / pass / remote turn change / restore).
  public int        TurnNumber      { get; internal set; } = 0;
  public int        CurrentPlayerId { get; internal set; } = 0;
  public bool       IsMyTurn        => CurrentPlayerId == PlayerId.Value;
  public IReadOnlyList<PlayerStanding> Scoreboard  { get; internal set; } = [];

  // The identity colour of the player whose turn it is. Drives the dice/turn UI so every
  // player (in-turn or spectating) sees whose turn it is. Falls back to the default accent
  // before any colour is known (e.g. mid-join). Looks in the scoreboard first, then the
  // lobby roster.
  public const string DefaultColor = "#FFE600";
  public string ActivePlayerColor =>
    PlayerColorFor(CurrentPlayerId);

  public string PlayerColorFor(int playerId)
  {
    var color = Scoreboard.FirstOrDefault(p => p.PlayerId == playerId)?.Color
                ?? Roster.FirstOrDefault(p => p.PlayerId == playerId)?.Color;
    return string.IsNullOrWhiteSpace(color) ? DefaultColor : color;
  }
  public string?    WinnerName      { get; internal set; }
  public bool       IsGameOver      => WinnerName is not null;
  public bool      Error     { get; private set; }

  // Lobby / waiting-room state.
  public string     GameStage    { get; internal set; } = string.Empty;
  public int        HostPlayerId { get; internal set; } = 0;
  public IReadOnlyList<PlayerStanding> Roster { get; internal set; } = [];
  public bool       IsHost       => PlayerId.Value != 0 && PlayerId.Value == HostPlayerId;
  public bool       IsInLobby    => GameStage == "WaitingForPlayers";
  
  public List<DiceInfo> DiceInPlay { get; private set; } =
  [
    DiceInfo.Unselected(index: 1, value: DieValue.One)
  ];
  
  public List<DiceInfo> KeptDice => DiceInPlay.Where(d => d.IsSelected).ToList();

  // Derived from DiceInPlay so the UI and the server payload can never disagree.
  // Don't add a parallel field — it leaks across turns and duplicates on re-drop.
  internal IReadOnlyList<int> DiceSetAside =>
    DiceInPlay.Where(d => d.IsSelected).Select(d => (int)d.Value).ToList();

  // Live preview of what the current selection would score (matched trick + points), via the
  // shared ScoreCalculator. Lets the UI show the value before the player commits with Keep.
  public ScoreBreakdown SelectionPreview => ScoreCalculator.Evaluate(DiceSetAside);

  // #286 — the local play stage, tracked by the BlazorState action handlers (roll → Keeping,
  // keep → Rolling, pass / remote turn change → reset). Drives per-action button gating via the
  // shared TurnActionPolicy; no API contract change (the server already owns the real rule).
  internal GameStageEnum PlayStage        { get; set; } = GameStageEnum.Rolling;
  // Whether the in-turn player has already rolled or kept this turn — gates Pass.
  internal bool          HasActedThisTurn { get; set; }
  // #409 — how many dice the in-turn player has kept this turn; with the stage it tells whether
  // the dice on the table are still theirs to keep (see TurnActionPolicy.CanSelectDice).
  internal int           DiceKeptThisTurn { get; set; }

  // #422 — the game stream version of the newest server snapshot applied to the shared view (lobby,
  // turn, scoreboard, winner; a spectator's table). Snapshots reach the store from broadcasts, the
  // player's own command responses and restores, in whatever order the network delivers them;
  // every one passes through ShouldApply, so the view never moves back to an older version.
  internal long AppliedVersion { get; set; }
  // #433 — the newest version applied by a payload that carries the WHOLE shared view. Every other
  // payload at a claimed version is dropped, so only a complete one may claim (SharedView.IsComplete).
  // A partial one (a lobby-shaped payload past the lobby) moves AppliedVersion but not the claim,
  // leaving that version to the full payload (TurnChanged, PlayerAbandoned, a restore, …).
  internal long ClaimedVersion { get; set; }

  // #422 — the one guard every server snapshot passes: apply it only if it is newer than what the
  // store shows, and record it. Older versions are dropped (GameNotifier re-reads the latest
  // snapshot, so duplicates and coalesced versions are normal); a complete payload at the version a
  // partial one showed still applies, a duplicate of a claimed or partial version does not. Version 0
  // means unknown (a server revision from before #422, or a snapshot stored before Version existed):
  // applied as it always was, without moving the guard. The in-turn player's own dice, selection and
  // turn score are local state the guard never touches (see RollDice / KeepDice / SetDiceAside).
  internal bool ShouldApply(long version, bool claimsVersion = true)
  {
    if (version <= 0) return true;
    if (version <= ClaimedVersion) return false;
    if (claimsVersion ? version < AppliedVersion : version <= AppliedVersion) return false;
    AppliedVersion = version;
    if (claimsVersion) ClaimedVersion = version;
    return true;
  }

  // Per-action validity from the shared policy, layered under "it's my turn" (off-turn or after
  // a win, everything is disabled). Bound by the Roll / Keep / Pass buttons.
  private ActionAvailability TurnActions =>
    IsMyTurn && !IsGameOver
      ? TurnActionPolicy.Evaluate(PlayStage, HasActedThisTurn, SelectionPreview.CanKeep, DiceKeptThisTurn)
      : new ActionAvailability(false, false, false);

  public bool CanRoll => TurnActions.CanRoll;
  public bool CanKeep => TurnActions.CanKeep;
  public bool CanPass => TurnActions.CanPass;

  // #409 — whether the dice on the table are the in-turn player's to select: the unkept dice of
  // their latest roll (the same shared rule the server's KeepDice / SetDiceAside validate with).
  // Binds the tray's read-only state.
  public bool CanSelectDice =>
    IsMyTurn && !IsGameOver && TurnActionPolicy.CanSelectDice(PlayStage, HasActedThisTurn, DiceKeptThisTurn);

  // #286/#288 — parses a server snapshot's stage string (GameStage.ToString()) back into the
  // shared GameStage enum, for restoring the local gating after a refresh / reconnect.
  internal static GameStageEnum ParseStage(string? stage) =>
    Enum.TryParse<GameStageEnum>(stage, out var parsed) ? parsed : GameStageEnum.Rolling;

  public  string    ErrorMessage     { get; private set; } = string.Empty;
  public  bool      ShowError        { get; private set; }

  public override void Initialize()
  {
    GameId          = new GameId(0);
    PlayerId        = new PlayerId(0);
    PlayerName      = new PlayerName(string.Empty);
    CurrentPlayerId = 0;
    Scoreboard      = [];
    WinnerName      = null;
    DiceInPlay      = [];
    GameStage       = string.Empty;
    HostPlayerId    = 0;
    Roster          = [];
    PlayStage        = GameStageEnum.Rolling;
    HasActedThisTurn = false;
    DiceKeptThisTurn = 0;
    AppliedVersion   = 0; // versions are per game stream; a new game starts from scratch
    ClaimedVersion   = 0;
  }
}

public record PlayerStanding(int PlayerId, string Name, int Score, string Color = "");

public record TurnScore(int Value);

public record GameId(int Value)
{
  public static implicit operator int(GameId id) => id.Value;
}

public record PlayerId(int Value)
{
  public static implicit operator int(PlayerId id) => id.Value;
}

public record PlayerName(string Value)
{
  public static implicit operator string(PlayerName name) => name.Value;
}
