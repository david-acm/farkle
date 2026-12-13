using Marten;
using Marten.Pagination;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine.Http;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.Features.GetGameHistory;

// GetGameHistory slice (#391). Read-only, like GetGame: no decider, no events, no broadcast — a
// paginated query over the Inline GameSummary projection, newest finished game first.
//
// Shape: GET /api/games/history rather than /api/players/{playerId}/games. A player id is a seat
// number that restarts at 1 in every game and auth is off by default, so there is no stable player
// identity to put in a path; the optional `player` filter matches a display name (case-insensitive),
// which is the only handle a player carries from one game to the next.
public static class GetGameHistoryEndpoint
{
  public const int DefaultPageSize = 20;
  public const int MaxPageSize = 100;

  [WolverineGet("/api/games/history")]
  public static async Task<Results<Ok<GameHistoryResponse>, ProblemHttpResult>> Get(
    IQuerySession query, CancellationToken ct, int? page = null, int? pageSize = null, string? player = null)
  {
    var pageNumber = page ?? 1;
    var size = pageSize ?? DefaultPageSize;
    // The offset (page - 1) * pageSize must fit the int Marten pages with, or the SQL OFFSET overflows.
    if (pageNumber < 1 || size is < 1 or > MaxPageSize || (long)(pageNumber - 1) * size > int.MaxValue)
    {
      return TypedResults.Problem(
        statusCode: 400,
        title: "InvalidPage",
        detail: $"page must be at least 1 and pageSize between 1 and {MaxPageSize}.");
    }

    var games = query.Query<GameSummary>().Where(s => s.IsFinished);
    if (!string.IsNullOrWhiteSpace(player))
    {
      var name = player.Trim().ToLowerInvariant();
      games = games.Where(s => s.PlayerNames.Contains(name));
    }

    var results = await games
      .OrderByDescending(s => s.FinishedAt)
      .ThenByDescending(s => s.Code)
      .ToPagedListAsync(pageNumber, size, ct);

    return TypedResults.Ok(new GameHistoryResponse(
      Page: pageNumber,
      PageSize: size,
      TotalCount: (int)results.TotalItemCount,
      Games: results.Select(GameHistoryMapper.ToEntry).ToArray()));
  }
}
