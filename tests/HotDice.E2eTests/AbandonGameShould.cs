using Microsoft.Playwright;

namespace HotDice.E2eTests;

/// <summary>
/// #392 — a player abandons a game in play, in a real browser against the real host:
/// Alice and Bob are in a two-player game; Bob taps "Abandon Game", confirms, and lands back on the
/// landing page, while Alice — without touching anything — is declared the winner over SignalR.
///
/// Runs at all three supported viewports and doubles as the storyboard evidence for the new control
/// (frames <c>392-abandon-{step}-{viewport}.png</c>): the in-play screen must still fit the viewport
/// with the button and with the confirmation prompt open (the no-scroll constraint).
/// </summary>
[Collection(StoryboardCollection.Name)]
[Trait("Category", "Storyboard")]
public class AbandonGameShould(StoryboardFixture fixture)
{
    private const int UiTimeoutMs = 15_000;

    private static string StoryboardDir =>
        Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "test-results", "storyboard"));

    public static IEnumerable<object[]> Viewports =>
    [
        ["mobile", 390, 844],
        ["medium", 1280, 800],
        ["large", 1920, 1080],
    ];

    [Theory]
    [MemberData(nameof(Viewports))]
    public async Task HandTheWinToTheOpponent_WhenAPlayerAbandonsATwoPlayerGame(string viewport, int width, int height)
    {
        var aliceContext = await fixture.NewContextAsync(width, height);
        var bobContext   = await fixture.NewContextAsync(width, height);
        var alice = await aliceContext.NewPageAsync();
        var bob   = await bobContext.NewPageAsync();
        Directory.CreateDirectory(StoryboardDir);
        Task CaptureAsync(IPage page, string step) =>
            page.ScreenshotAsync(new() { Path = Path.Join(StoryboardDir, $"392-abandon-{step}-{viewport}.png"), FullPage = true });
        try
        {
            var gameId = await GameFlow.StartNewGameFromLandingAsync(alice, "Alice");
            await alice.WaitForSelectorAsync("[data-testid='lobby']", new() { Timeout = UiTimeoutMs });
            await GameFlow.JoinExistingGameFromLandingAsync(bob, "Bob", gameId);
            await bob.WaitForSelectorAsync("[data-testid='waiting-for-host']", new() { Timeout = UiTimeoutMs });

            await alice.WaitForSelectorAsync("[data-testid='start-game-button']:not([disabled])", new() { Timeout = UiTimeoutMs });
            await alice.ClickAsync("[data-testid='start-game-button']");
            await alice.WaitForSelectorAsync("[data-testid='my-turn-indicator']", new() { Timeout = UiTimeoutMs });
            await bob.WaitForSelectorAsync("[data-testid='waiting-indicator']", new() { Timeout = UiTimeoutMs });

            // 1. The in-play screen offers the control and still fits the viewport.
            await bob.WaitForSelectorAsync("[data-testid='abandon-game-button']", new() { Timeout = UiTimeoutMs });
            await CaptureAsync(bob, "1-button");
            await AssertFitsViewportAsync(bob, "with the Abandon Game button");

            // 2. Tapping it asks first — nothing has been abandoned yet.
            await bob.ClickAsync("[data-testid='abandon-game-button']");
            await bob.WaitForSelectorAsync("[data-testid='abandon-game-confirm']", new() { Timeout = UiTimeoutMs });
            await CaptureAsync(bob, "2-confirm");
            await AssertFitsViewportAsync(bob, "with the confirmation prompt open");
            (await alice.Locator("[data-testid='scoreboard']").InnerTextAsync())
                .Should().Contain("Bob", "Bob has only been asked to confirm");

            // 3. Confirming sends Bob back to the landing page…
            await bob.ClickAsync("[data-testid='abandon-game-confirm']");
            await bob.WaitForSelectorAsync("[data-testid='start-new-game']", new() { Timeout = UiTimeoutMs });
            new Uri(bob.Url).AbsolutePath.Should().Be("/");
            await CaptureAsync(bob, "3-left");

            // …and Alice wins on the spot, pushed over SignalR with no refresh.
            await alice.GetByText("Alice wins!").WaitForAsync(new() { Timeout = UiTimeoutMs });
            var scoreboard = await alice.Locator("[data-testid='scoreboard']").InnerTextAsync();
            scoreboard.Should().NotContain("Bob", "the departed player leaves the scoreboard");
            (await alice.Locator("[data-testid='abandon-game-button']").CountAsync())
                .Should().Be(0, "a finished game cannot be abandoned");
            await CaptureAsync(alice, "4-opponent-wins");
            await AssertFitsViewportAsync(alice, "after the opponent left");

            // Bob's browser forgot the seat: reopening the game shows the join form, not the old view.
            await bob.GotoAsync($"/games/{gameId}", new() { WaitUntil = WaitUntilState.Commit });
            await bob.WaitForSelectorAsync("[placeholder='Your name']", new() { Timeout = GameFlow.WasmTimeoutMs });
        }
        finally
        {
            await aliceContext.CloseAsync();
            await bobContext.CloseAsync();
        }
    }

    // The no-scroll constraint, as far as this control can affect it: the in-play column
    // (.play-area, a fixed-height flex column) must still end inside the viewport and nothing may
    // overflow sideways. (The page itself is 16px taller than the viewport on main today — the
    // layout's bottom padding below the column — independent of this control, so the document
    // height is deliberately not what is asserted here.)
    private static async Task AssertFitsViewportAsync(IPage page, string when)
    {
        var overflow = await page.EvaluateAsync<double[]>(
            "() => [document.querySelector('.play-area').getBoundingClientRect().bottom - window.innerHeight, document.documentElement.scrollWidth - window.innerWidth]");
        overflow[0].Should().BeLessThanOrEqualTo(0, $"the in-play column must end inside the viewport {when}");
        overflow[1].Should().BeLessThanOrEqualTo(0, $"the game screen must not scroll horizontally {when}");
    }
}
