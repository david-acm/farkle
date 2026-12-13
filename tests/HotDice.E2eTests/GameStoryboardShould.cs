using System.Net.Http.Json;

namespace HotDice.E2eTests;

/// <summary>
/// Multi-viewport storyboard capture (issue #98). For each common screen size the test
/// drives the host's view through the opening of a game and screenshots the page
/// immediately before each user interaction:
///
///   01-landing → 02-lobby → 03-roll → 04-select → 05-keep → 05b-keep-leftover → 06-pass
///     → 07-feedback-hint → 08-feedback-form   (#277: the global feedback icon, in-game)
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
        ["01-landing", "02-lobby", "03-roll", "04-select", "05-keep", "05b-keep-leftover", "06-pass",
         "07-feedback-hint", "08-feedback-form"];

    private static string StoryboardDir =>
        Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "test-results", "storyboard"));

    public static IEnumerable<object[]> Viewports =>
    [
        ["mobile", 390, 844],   // common phone portrait
        ["medium", 1280, 800],  // medium desktop / laptop
        ["large", 1920, 1080],  // large desktop
        ["short", 320, 568],    // #432 — a short phone (the Android API 36 shell's CSS viewport)
        ["small", 360, 568],    // #432 — the nightly low-end cell (Android small_phone profile)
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
            await AssertFeedbackWidgetIsUnobtrusiveAsync(page, "03-roll", viewport);
            await CaptureAsync(page, "03-roll", viewport, width, height);
            await page.ClickAsync("button:has-text('Roll')");
            await page.WaitForSelectorAsync(".die-container", new() { Timeout = 15_000 });

            // 4. Select — before tapping a scoring die to select it.
            await AssertFeedbackWidgetIsUnobtrusiveAsync(page, "04-select", viewport);
            await CaptureAsync(page, "04-select", viewport, width, height);
            await GameFlow.TapDieAsync(page, 0);
            await page.Locator(".dice-tray-die.selected").First
                .WaitForAsync(new() { Timeout = 10_000 });

            // 5. Keep — before committing the selected dice.
            await AssertFeedbackWidgetIsUnobtrusiveAsync(page, "05-keep", viewport);
            await CaptureAsync(page, "05-keep", viewport, width, height);
            await page.ClickAsync("button:has-text('Keep')");
            await WaitForTrayAsync(page, dice: 5);

            // 5b. Keep a leftover (#409) — after a keep, another scoring die of the same roll can
            // still be selected and kept before rolling again. Every scripted die is a 1, so the
            // first leftover scores; capture with it selected and Keep enabled, then keep it.
            await GameFlow.TapDieAsync(page, 0);
            await page.Locator(".dice-tray-die.selected").First
                .WaitForAsync(new() { Timeout = 10_000 });
            await page.WaitForSelectorAsync("button:has-text('Keep'):not([disabled])",
                new() { Timeout = 10_000 });
            await AssertFeedbackWidgetIsUnobtrusiveAsync(page, "05b-keep-leftover", viewport);
            await CaptureAsync(page, "05b-keep-leftover", viewport, width, height);
            await page.ClickAsync("button:has-text('Keep')");
            await page.WaitForTimeoutAsync(300);

            // 6. Pass — before passing the turn.
            await AssertFeedbackWidgetIsUnobtrusiveAsync(page, "06-pass", viewport);
            await CaptureAsync(page, "06-pass", viewport, width, height);

            // 7. Feedback hint (#277) — a rage burst pulses the icon and shows the prompt. The
            // widget is position: fixed, so neither the icon nor the prompt may add any scroll
            // or land on a turn action.
            await GameFlow.RageClickAsync(page, "[data-testid='scoreboard']");
            await page.WaitForSelectorAsync("[data-testid='feedback-hint']", new() { Timeout = 5_000 });
            await AssertFeedbackWidgetIsUnobtrusiveAsync(page, "07-feedback-hint", viewport);
            (await GameFlow.IsFullyInViewportAsync(page, "[data-testid='feedback-hint']"))
                .Should().BeTrue($"the prompt must be fully visible at {viewport}");
            await CaptureAsync(page, "07-feedback-hint", viewport, width, height);

            // 8. Feedback form — opened over the game; it must fit the viewport without scroll.
            await page.ClickAsync("[data-testid='feedback-button']");
            await page.WaitForSelectorAsync("[data-testid='feedback-form']", new() { Timeout = 5_000 });
            (await GameFlow.ScrollAddedByFeedbackWidgetAsync(page))
                .Should().Equal([0, 0], $"the open feedback form must not add scroll at {viewport}");
            (await GameFlow.IsFullyInViewportAsync(page, "[data-testid='feedback-form']"))
                .Should().BeTrue($"the feedback form must fit the {viewport} viewport");
            await CaptureAsync(page, "08-feedback-form", viewport, width, height);
        }
        finally
        {
            await context.CloseAsync();
        }

        foreach (var step in Steps)
            File.Exists(Path.Join(StoryboardDir, $"{step}-{viewport}.png"))
                .Should().BeTrue($"frame {step}-{viewport}.png should have been captured");
    }

    // Waits until a keep has landed: the kept dice left the tray and nothing is selected.
    private static Task WaitForTrayAsync(IPage page, int dice) =>
        page.WaitForFunctionAsync(
            "n => document.querySelectorAll('.dice-tray-die').length === n" +
            " && !document.querySelector('.dice-tray-die.selected')",
            dice, new() { Timeout = 10_000 });

    // #277 — the feedback icon is on every screen, so at every in-game frame it must leave the
    // Roll / Keep / Pass Turn buttons uncovered and contribute nothing to the page's scroll size.
    private static async Task AssertFeedbackWidgetIsUnobtrusiveAsync(IPage page, string step, string viewport)
    {
        (await GameFlow.ActionsCoveredByFeedbackIconAsync(page))
            .Should().BeEmpty($"the feedback icon must not cover a turn action at {step}/{viewport}");
        (await GameFlow.ScrollAddedByFeedbackWidgetAsync(page))
            .Should().Equal([0, 0], $"the feedback widget must not add scroll at {step}/{viewport}");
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
