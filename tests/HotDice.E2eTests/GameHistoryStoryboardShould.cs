using HotDice.Domain.GameAggregate;
using HotDice.SharedKernel.Turns;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using static HotDice.Domain.GameAggregate.GameEvents;

namespace HotDice.E2eTests;

/// <summary>
/// #391 — storyboard frames of the game-history page at the three supported viewports, with more
/// finished games than fit on one page. The page itself must not scroll (the no-scroll rule); the
/// list of games scrolls inside its own container, which is the one place the layout allows it.
/// Finished games are appended straight to Marten (the Inline GameSummary projection runs on every
/// append), so no browser has to play a dozen games to a win.
/// </summary>
[Collection(StoryboardCollection.Name)]
[Trait("Category", "Storyboard")]
public class GameHistoryStoryboardShould(StoryboardFixture fixture)
{
    private static string StoryboardDir =>
        Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "test-results", "storyboard"));

    public static IEnumerable<object[]> Viewports =>
    [
        ["mobile", 390, 844],
        ["medium", 1280, 800],
        ["large", 1920, 1080],
    ];

    private static readonly (string Winner, string[] Others)[] Tables =
    [
        ("Alice", ["Bob"]),
        ("Bob", ["Alice", "Carol"]),
        ("Carol", ["Dan", "Erin", "Alice"]),
    ];

    private static System.Collections.Immutable.ImmutableArray<Player> Order(string[] names) =>
        [.. names.Select((n, seat) => new Player(seat + 1, n))];

    private async Task SeedFinishedGamesAsync()
    {
        // Idempotent: the three viewport runs (and a developer's reused FARKLE_TEST_PG database) share
        // one store, so only append games whose streams don't exist yet.
        var store = fixture.Factory.Services.GetRequiredService<IDocumentStore>();
        for (var i = 0; i < 14; i++)
        {
            var code = 900_100 + i;
            await using (var query = store.QuerySession())
                if (await query.Events.FetchStreamStateAsync($"game-{code}") is not null) continue;

            var (winner, others) = Tables[i % Tables.Length];
            var names = new[] { winner }.Concat(others).ToArray();
            var events = new List<object> { new V1.GameStarted(code) };
            events.AddRange(names.Select((n, seat) => new V2.PlayerJoined(seat + 1, n, PlayerColors.For(seat + 1))));
            events.Add(new V1.GamePlayStarted(1));
            for (var seat = 2; seat <= names.Length; seat++)
            {
                events.Add(new V2.DiceRolled(seat, [5, 2, 3, 4, 6, 2], new Score(0), GameStage.Keeping));
                events.Add(new V1.TurnPassed(seat, Order(names), (250 * seat) + (50 * i)));
            }

            events.Add(new V2.DiceRolled(1, [1, 1, 1, 1, 5, 5], new Score(0), GameStage.Keeping));
            events.Add(new V1.TurnPassed(1, Order(names), 5000 + (50 * i)));
            events.Add(new V1.GameWon(1, 5000 + (50 * i)));

            await using var session = store.LightweightSession();
            session.Events.StartStream($"game-{code}", events.ToArray());
            await session.SaveChangesAsync();
        }
    }

    [Theory]
    [MemberData(nameof(Viewports))]
    public async Task CaptureTheHistoryPage(string viewport, int width, int height)
    {
        Directory.CreateDirectory(StoryboardDir);
        await SeedFinishedGamesAsync();

        var context = await fixture.NewContextAsync(width, height);
        var page    = await context.NewPageAsync();
        try
        {
            await page.GotoAsync("/history", new() { WaitUntil = WaitUntilState.Commit });
            await page.WaitForSelectorAsync("[data-testid='history-entry']",
                new() { Timeout = GameFlow.WasmTimeoutMs });

            var path = Path.Join(StoryboardDir, $"07-history-{viewport}.png");
            await page.ScreenshotAsync(new() { Path = path, FullPage = true });

            // No-scroll rule: the document fits the viewport; only the list container scrolls.
            var documentHeight = await page.EvaluateAsync<int>("document.documentElement.scrollHeight");
            documentHeight.Should().BeLessThanOrEqualTo(height, "the history page itself must not scroll");
            if (viewport != "mobile") return;
            var listScrolls = await page.EvaluateAsync<bool>(
                "(() => { const l = document.querySelector(\"[data-testid='history-list']\"); return l.scrollHeight > l.clientHeight; })()");
            listScrolls.Should().BeTrue("on a phone a page of games overflows into the list's own scroll container");
        }
        finally
        {
            await context.CloseAsync();
        }
    }
}
