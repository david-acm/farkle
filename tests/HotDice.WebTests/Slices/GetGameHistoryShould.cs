using HotDice.Domain.GameAggregate;
using HotDice.Features.GetGameHistory;
using HotDice.SharedKernel.Turns;
using HotDice.WebTests.Harness;
using JasperFx.Events.Daemon;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Kiota.Abstractions;
using static HotDice.Domain.GameAggregate.GameEvents;

namespace HotDice.WebTests.Slices;

// GetGameHistory slice (GET /api/games/history, #391): reads the Inline GameSummary projection.
// Finished games are seeded by appending their streams straight to Marten — the projection runs on
// every append regardless of who appends, and the write slices that emit these events are covered by
// their own tests. In-progress games come through the real HTTP write path.
[Collection(IntegrationCollection.Name)]
public class GetGameHistoryShould(AppFixture fixture) : IntegrationTest(fixture)
{
  private IDocumentStore Store => Host.Services.GetRequiredService<IDocumentStore>();

  private static object[] WonGame(int code, string winner, string loser, int winningScore = 5100) =>
  [
    new V1.GameStarted(code),
    new V2.PlayerJoined(1, winner, PlayerColors.For(1)),
    new V2.PlayerJoined(2, loser, PlayerColors.For(2)),
    new V1.GamePlayStarted(1),
    new V2.DiceRolled(1, [1, 1, 1, 1, 5, 5], new Score(0), GameStage.Keeping),
    new V1.TurnPassed(1, [new Player(2, loser), new Player(1, winner)], winningScore),
    new V1.GameWon(1, winningScore),
  ];

  private async Task SeedAsync(int code, params object[] events)
  {
    await using var session = Store.LightweightSession();
    session.Events.StartStream($"game-{code}", events);
    await session.SaveChangesAsync();
  }

  [Fact]
  public async Task ListOnlyFinishedGamesNewestFirst()
  {
    await SeedAsync(100_001, WonGame(100_001, "Alice", "Bob"));
    await SeedAsync(100_002, WonGame(100_002, "Carol", "Dan", winningScore: 6000));
    var (inPlay, _, _) = await StartTwoPlayerGameAsync();   // real write path, never finished

    var history = await Client.Api.Games.History.GetAsync();

    Assert.NotNull(history);
    Assert.Equal(2, history!.TotalCount);
    Assert.Equal([100_002, 100_001], history.Games!.Select(g => g.GameId!.Value));
    Assert.DoesNotContain(history.Games!, g => g.GameId == inPlay);

    var newest = history.Games![0];
    Assert.Equal("Carol", newest.Players!.Single(p => p.PlayerId == newest.WinnerPlayerId).Name);
    Assert.Equal(6000, newest.TopScore);
    Assert.Equal(["Carol", "Dan"], newest.Players!.Select(p => p.Name));
    Assert.NotNull(newest.StartedAt);
    Assert.InRange(newest.FinishedAt!.Value, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(1));
    Assert.True(newest.StartedAt <= newest.FinishedAt);
  }

  [Fact]
  public async Task PageThroughTheHistory()
  {
    foreach (var code in new[] { 200_001, 200_002, 200_003 })
      await SeedAsync(code, WonGame(code, "Alice", "Bob"));

    var first = await Client.Api.Games.History.GetAsync(c =>
    {
      c.QueryParameters.Page = 1;
      c.QueryParameters.PageSize = 2;
    });
    var second = await Client.Api.Games.History.GetAsync(c =>
    {
      c.QueryParameters.Page = 2;
      c.QueryParameters.PageSize = 2;
    });

    Assert.Equal(3, first!.TotalCount);
    Assert.Equal(1, first.Page);
    Assert.Equal(2, first.PageSize);
    Assert.Equal([200_003, 200_002], first.Games!.Select(g => g.GameId!.Value));
    Assert.Equal([200_001], second!.Games!.Select(g => g.GameId!.Value));
  }

  [Fact]
  public async Task ScopeTheHistoryToAPlayerNameIgnoringCase()
  {
    await SeedAsync(300_001, WonGame(300_001, "Alice", "Bob"));
    await SeedAsync(300_002, WonGame(300_002, "Carol", "Dan"));
    await SeedAsync(300_003, WonGame(300_003, "Erin", "alice"));

    var history = await Client.Api.Games.History.GetAsync(c => c.QueryParameters.Player = "ALICE");

    Assert.Equal(2, history!.TotalCount);
    Assert.Equal([300_003, 300_001], history.Games!.Select(g => g.GameId!.Value));
  }

  [Theory]
  [InlineData(0, 20)]
  [InlineData(1, 0)]
  [InlineData(1, 101)]
  [InlineData(int.MaxValue, 100)]   // (page - 1) * pageSize would overflow the SQL OFFSET
  public async Task RejectAnOutOfRangePageWithABadRequest(int page, int pageSize)
  {
    var ex = await Assert.ThrowsAsync<ApiException>(() => Client.Api.Games.History.GetAsync(c =>
    {
      c.QueryParameters.Page = page;
      c.QueryParameters.PageSize = pageSize;
    }));

    Assert.Equal(400, ex.ResponseStatusCode);
  }

  // The summary is Inline, so games stored before it existed have no summary document until the
  // projection is rebuilt from their streams (the `projections rebuild` CLI does exactly this).
  [Fact]
  public async Task RebuildTheHistoryFromStreamsStoredBeforeTheProjectionExisted()
  {
    await SeedAsync(400_001, WonGame(400_001, "Alice", "Bob"));
    await using (var session = Store.LightweightSession())
    {
      session.DeleteWhere<GameSummary>(_ => true);   // as if the stream predates the projection
      await session.SaveChangesAsync();
    }

    Assert.Equal(0, (await Client.Api.Games.History.GetAsync())!.TotalCount);

    using var daemon = await Store.BuildProjectionDaemonAsync();
    await daemon.RebuildProjectionAsync<GameSummaryProjection>(CancellationToken.None);

    var history = await Client.Api.Games.History.GetAsync();
    var rebuilt = Assert.Single(history!.Games!);
    Assert.Equal(400_001, rebuilt.GameId);
    Assert.Equal("Alice", rebuilt.Players!.Single(p => p.PlayerId == rebuilt.WinnerPlayerId).Name);
    Assert.Equal(5100, rebuilt.TopScore);
  }

  // A game already in progress when the projection is deployed has no summary until its next event.
  // That event must catch the summary up from the stream's history, not start a summary mid-game.
  [Fact]
  public async Task CatchUpAGameThatWasInProgressWhenTheProjectionArrived()
  {
    var events = WonGame(500_001, "Alice", "Bob");
    await SeedAsync(500_001, events[..4]);
    await using (var session = Store.LightweightSession())
    {
      session.DeleteWhere<GameSummary>(_ => true);
      await session.SaveChangesAsync();
    }

    await using (var session = Store.LightweightSession())
    {
      session.Events.Append("game-500001", events[4..]);
      await session.SaveChangesAsync();
    }

    var rebuilt = Assert.Single((await Client.Api.Games.History.GetAsync())!.Games!);
    Assert.Equal(500_001, rebuilt.GameId);
    Assert.Equal(["Alice", "Bob"], rebuilt.Players!.Select(p => p.Name));
    Assert.True(rebuilt.StartedAt < rebuilt.FinishedAt, "the start time comes from GameStarted, not the catch-up event");
  }

  [Fact]
  public async Task KeepNonGameStreamsOutOfTheHistoryModel()
  {
    await Client.Api.Feedback.PostAsync(new HotDice.ApiClient.Models.SubmitFeedbackRequest
    {
      SessionId = $"sess-{Guid.NewGuid():N}", Message = "dice look odd", Sentiment = "Down", Route = "/history",
    });

    await using var query = Store.QuerySession();
    Assert.Equal(0, await query.Query<GameSummary>().CountAsync());
  }
}
