using System.Net.Http.Json;

namespace HotDice.E2eTests;

/// <summary>
/// Multi-viewport storyboard capture (issue #98). For each common screen size the test
/// drives the host's view through the opening of a game and screenshots the page
/// immediately before each user interaction:
///
///   01-landing → 02-lobby → 03-roll → 04-select → 05-keep → 06-pass
///
/// Frames are written to <c>test-results/storyboard/{step}-{viewport}.png</c> so they
/// sort in interaction order and group by viewport. The backend is Marten + Wolverine on a
/// lightweight Postgres Testcontainer (ADR 0004); a deterministic dice source guarantees a
/// scoring die so the keep/pass stages render every time.
///
/// The player-advancing steps (landing nav, start game, tap die) are reused from the
/// shared <see cref="GameFlow"/> helpers that the happy-path E2E also uses.
/// </summary>
[Collection(StoryboardCollection.Name)]
[Trait("Category", "Storyboard")]
public class GameStoryboardShould(StoryboardFixture fixture)
{
    private static readonly string[] Steps =
        ["01-landing", "02-lobby", "03-roll", "04-select", "05-keep", "06-pass"];

    private static string StoryboardDir =>
        Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "test-results", "storyboard"));

    public static IEnumerable<object[]> Viewports =>
    [
        ["mobile", 390, 844],   // common phone portrait
        ["medium", 1280, 800],  // medium desktop / laptop
        ["large", 1920, 1080],  // large desktop
    ];

    [Theory]
    [MemberData(nameof(Viewports))]
    public async Task CaptureOpeningStoryboard(string viewport, int width, int height)
    {
        Directory.CreateDirectory(StoryboardDir);

        var context = await fixture.NewContextAsync(width, height);
        var page    = await context.NewPageAsync();
        try
        {
            // 1. Landing — before starting a new game.
            await GameFlow.GotoLandingAndWaitForWasmAsync(page);
            await CaptureAsync(page, "01-landing", viewport, width, height);

            // Host starts a new game and auto-joins via the ?name= query param.
            var gameId = await GameFlow.StartNewGameAsync(page, "Alice");
            await page.WaitForSelectorAsync("[data-testid='lobby']", new() { Timeout = 15_000 });

            // 2. Lobby — add a second player so the host can begin, then capture before starting.
            await AddSecondPlayerAsync(gameId, "Bob");
            await WaitForStartEnabledAsync(page);
            await CaptureAsync(page, "02-lobby", viewport, width, height);

            // Begin the game; the host (Alice) is in turn.
            await page.ClickAsync("[data-testid='start-game-button']");
            await page.WaitForSelectorAsync("[data-testid='my-turn-indicator']", new() { Timeout = 15_000 });

            // 3. Roll — before rolling the dice.
            await CaptureAsync(page, "03-roll", viewport, width, height);
            await page.ClickAsync("button:has-text('Roll')");
            await page.WaitForSelectorAsync(".die-container", new() { Timeout = 15_000 });

            // 4. Select — before tapping a scoring die to select it.
            await CaptureAsync(page, "04-select", viewport, width, height);
            await GameFlow.TapDieAsync(page, 0);
            await page.Locator(".dice-tray-die.selected").First
                .WaitForAsync(new() { Timeout = 10_000 });

            // 5. Keep — before committing the selected dice.
            await CaptureAsync(page, "05-keep", viewport, width, height);
            await page.ClickAsync("button:has-text('Keep')");
            await page.WaitForTimeoutAsync(300);

            // 6. Pass — before passing the turn.
            await CaptureAsync(page, "06-pass", viewport, width, height);
        }
        finally
        {
            await context.CloseAsync();
        }

        foreach (var step in Steps)
            File.Exists(Path.Join(StoryboardDir, $"{step}-{viewport}.png"))
                .Should().BeTrue($"frame {step}-{viewport}.png should have been captured");
    }

    // Captures a full-page frame and enforces the no-scroll rule (CLAUDE.md): a full-page capture
    // is exactly the viewport only when the page fits; anything larger means the screen scrolls.
    private static async Task CaptureAsync(IPage page, string step, string viewport, int width, int height)
    {
        var png = await page.ScreenshotAsync(new()
        {
            Path     = Path.Join(StoryboardDir, $"{step}-{viewport}.png"),
            FullPage = true,
        });

        PngSize(png).Should().Be((width, height),
            $"frame {step}-{viewport} must fit the {width}x{height} viewport without scrolling");
    }

    // Width and height from the PNG's IHDR chunk (big-endian, bytes 16-23).
    private static (int Width, int Height) PngSize(byte[] png) =>
        (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)),
         System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)));

    private async Task AddSecondPlayerAsync(int gameId, string name)
    {
        using var client = fixture.CreateApiClient();
        var response = await client.PostAsJsonAsync($"/api/games/{gameId}/players",
            new { gameId, playerName = name });
        response.EnsureSuccessStatusCode();
    }

    // The host's Start button enables once the roster has two players. The second player
    // was added out-of-band via the API, so reload to re-read the roster from the server
    // snapshot (GET /api/games/{id}) — deterministic, unlike waiting on the SignalR
    // PlayerJoined push which may not arrive promptly in CI.
    private static async Task WaitForStartEnabledAsync(IPage page)
    {
        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.Commit });
        await page.WaitForSelectorAsync("[data-testid='start-game-button']:not([disabled])",
            new() { Timeout = GameFlow.WasmTimeoutMs });
    }
}
