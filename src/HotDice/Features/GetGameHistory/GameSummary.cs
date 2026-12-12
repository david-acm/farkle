using HotDice.Domain.GameAggregate;
using HotDice.SharedKernel.Turns;

namespace HotDice.Features.GetGameHistory;

// #391 — the game-history read model: one document per "game-{code}" stream, kept by the Inline
// GameSummaryProjection. It carries the game folded by GameState's own pure fold (so the history can
// never disagree with the game about players, scores or the winner) plus what the snapshot doesn't
// know: when the game started and finished. "Finished" means the folded game reached
// GameStage.Finished, by whatever event got it there (GameWon today), rather than a second list of
// terminal events to keep in sync.
public record GameSummary
{
  public string Id { get; init; } = "";
  public int Code { get; init; }
  public DateTimeOffset StartedAt { get; init; }
  public DateTimeOffset? FinishedAt { get; init; }
  public bool IsFinished { get; init; }

  // Lower-cased display names for the optional player filter. Names are the only cross-game handle a
  // player has: seat ids restart at 1 in every game and auth is off by default.
  public string[] PlayerNames { get; init; } = [];

  public GameState Game { get; init; } = new();

  // Pure fold step, shared by the projection and the unit tests: apply one event (with the time
  // Marten stored it at) to the summary so far. Null means the stream had no summary yet.
  public static GameSummary Next(GameSummary? summary, object @event, DateTimeOffset timestamp)
  {
    var current = summary ?? new GameSummary { StartedAt = timestamp };
    var game = GameState.Fold(current.Game, @event);
    var finishing = !current.IsFinished && game.GameStage == GameStage.Finished;

    return current with
    {
      Id = game.Id,
      Code = game.Code,
      Game = game,
      IsFinished = current.IsFinished || finishing,
      FinishedAt = finishing ? timestamp : current.FinishedAt,
      PlayerNames = game.Players
        .Select(p => p.Name.Trim().ToLowerInvariant())
        .OrderBy(n => n, StringComparer.Ordinal)
        .ToArray(),
    };
  }
}
