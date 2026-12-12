using System.Text.Json;
using System.Text.RegularExpressions;

namespace HotDice.E2eTests;

/// <summary>
/// Shared Playwright helpers that drive a player through the opening stages of a game
/// (landing → start/join → roll → tap-to-select). Extracted from the happy-path test so the
/// infra-light storyboard capture can reuse the exact same flow against a different
/// (in-memory) backend without duplicating the selectors/timing logic.
/// </summary>
internal static class GameFlow
{
    public const int WasmTimeoutMs = 120_000;

    // Loads the landing page and waits for WASM hydration (the Start button appears).
    // Full-page navigation (GotoAsync) restarts WASM, giving a fresh BlazorState store
    // with no player-specific data from a previous game session.
    public static async Task GotoLandingAndWaitForWasmAsync(IPage page)
    {
        // WaitUntilState.Commit fires as soon as the server sends response headers,
        // before any CSS or JS is fetched. This bypasses the render-blocking
        // fonts.googleapis.com link that causes GotoAsync to time out waiting for Load.
        await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.Commit });
        await page.WaitForSelectorAsync("[data-testid='start-new-game']",
            new() { Timeout = WasmTimeoutMs });
    }

    // Hosts a new game from the landing page: enters a name, clicks "Start New Game",
    // waits for navigation to /games/{id}, and returns the server-generated id.
    // Assumes the landing page is already loaded (see GotoLandingAndWaitForWasmAsync) so
    // a caller may screenshot the landing frame before this interaction.
    public static async Task<int> StartNewGameAsync(IPage page, string playerName)
    {
        // The Start card's name field is the first 'Your name' input.
        await page.Locator("[placeholder='Your name']").First.FillAsync(playerName);
        // Only click once the bind has enabled the button (avoids a default-timeout
        // wait if the value hasn't propagated yet).
        await page.WaitForSelectorAsync("[data-testid='start-new-game']:not([disabled])",
            new() { Timeout = WasmTimeoutMs });
        await page.ClickAsync("[data-testid='start-new-game']");
        await page.WaitForURLAsync(new Regex(@"/games/\d+"), new() { Timeout = WasmTimeoutMs });
        var match = Regex.Match(page.Url, @"/games/(\d+)");
        return int.Parse(match.Groups[1].Value);
    }

    // Loads the landing page and hosts a new game in one step.
    public static async Task<int> StartNewGameFromLandingAsync(IPage page, string playerName)
    {
        await GotoLandingAndWaitForWasmAsync(page);
        return await StartNewGameAsync(page, playerName);
    }

    // Joins an existing game from the landing page using its share code.
    public static async Task JoinExistingGameFromLandingAsync(IPage page, string playerName, int gameId)
    {
        await GotoLandingAndWaitForWasmAsync(page);
        // The Join card's name field is the second 'Your name' input.
        await page.Locator("[placeholder='Your name']").Last.FillAsync(playerName);
        await page.FillAsync("[placeholder='Game code']", gameId.ToString());
        await page.WaitForSelectorAsync("[data-testid='join-existing-game']:not([disabled])",
            new() { Timeout = WasmTimeoutMs });
        await page.ClickAsync("[data-testid='join-existing-game']");
        await page.WaitForURLAsync(new Regex(@"/games/\d+"), new() { Timeout = WasmTimeoutMs });
    }

    // Tap-to-select (#182): tapping the n-th die in the tray toggles its selection. The
    // tray order matches the roll order, so `index` is the die's roll index.
    public static Task TapDieAsync(IPage page, int index) =>
        page.Locator(".dice-tray-die").Nth(index).ClickAsync();

    // #277 — a rage burst: five real pointer clicks on the same inert spot (the padding in the
    // bottom-right corner of the page content — inside the layout, on no control). Real input, so
    // it travels the same path a frustrated user's taps do; Playwright fires them milliseconds
    // apart, well inside the 1000 ms window.
    public static async Task RageClickAsync(IPage page)
    {
        var box = await page.Locator(".mud-main-content").BoundingBoxAsync()
                  ?? throw new InvalidOperationException("page content not rendered");
        var x = box.X + box.Width - 6;
        var y = box.Y + box.Height - 6;
        for (var i = 0; i < 5; i++)
            await page.Mouse.ClickAsync((float)x, (float)y);
    }

    // #277 — the floating feedback icon must never sit on top of a turn action. Returns the labels
    // of any Roll / Keep / Pass Turn button whose box intersects the icon's box (empty = clear).
    public static Task<string[]> ActionsCoveredByFeedbackIconAsync(IPage page) =>
        page.EvaluateAsync<string[]>("""
            () => {
                const icon = document.querySelector("[data-testid='feedback-button']");
                if (!icon) return ["<feedback icon missing>"];
                const a = icon.getBoundingClientRect();
                return [...document.querySelectorAll(".play-controls button")]
                    .filter(b => {
                        const r = b.getBoundingClientRect();
                        return a.left < r.right && r.left < a.right && a.top < r.bottom && r.top < a.bottom;
                    })
                    .map(b => b.textContent.trim());
            }
            """);

    // #277 — how much the feedback widget adds to the page's scrollable size: the document's
    // scroll extent with the widget in place minus the extent with it removed from layout. Zero in
    // both axes means the widget (icon, hint or open form) introduces no scroll of its own.
    public static Task<int[]> ScrollAddedByFeedbackWidgetAsync(IPage page) =>
        page.EvaluateAsync<int[]>("""
            () => {
                const doc = document.documentElement;
                const widget = document.querySelector(".feedback-widget");
                const withWidget = [doc.scrollWidth, doc.scrollHeight];
                const previous = widget.style.display;
                widget.style.display = "none";
                const without = [doc.scrollWidth, doc.scrollHeight];
                widget.style.display = previous;
                return [withWidget[0] - without[0], withWidget[1] - without[1]];
            }
            """);

    // #277 — true when the element is entirely inside the visible viewport (nothing cut off).
    public static Task<bool> IsFullyInViewportAsync(IPage page, string selector) =>
        page.EvaluateAsync<bool>("""
            selector => {
                const r = document.querySelector(selector).getBoundingClientRect();
                return r.left >= 0 && r.top >= 0 && r.right <= window.innerWidth && r.bottom <= window.innerHeight;
            }
            """, selector);

    public static int[] ParseDiceValues(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("diceValues")
            .EnumerateArray()
            .Select(v => v.GetInt32())
            .ToArray();
    }
}
