namespace HotDice.E2eTests;

/// <summary>
/// The privacy policy and support pages are the public URLs the app-store listings point at
/// (Refs #341). A store reviewer arrives by deep link, signed out, on any device — so this opens
/// each route directly (a full document load the server must route, not an in-app navigation),
/// waits for the WASM page to render, asserts it reads without sideways scrolling, and captures a
/// storyboard frame per viewport as visual evidence. These are documents, so unlike the game
/// screens they may scroll vertically. Storyboard collection (in-memory backend, no Docker).
/// </summary>
[Collection(StoryboardCollection.Name)]
[Trait("Category", "Storyboard")]
public class DocumentPagesShould(StoryboardFixture fixture)
{
    private static string StoryboardDir =>
        Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "test-results", "storyboard"));

    public static IEnumerable<object[]> Pages()
    {
        (string Step, string Route, string Heading)[] pages =
        [
            ("10-privacy", "/privacy", "Privacy policy"),
            ("11-support", "/support", "Support"),
            ("12-about",   "/about",   "About"),
        ];
        (string Name, int Width, int Height)[] viewports =
        [
            ("mobile", 390, 844), ("medium", 1280, 800), ("large", 1920, 1080),
        ];
        foreach (var p in pages)
        {
            foreach (var v in viewports)
                yield return [p.Step, p.Route, p.Heading, v.Name, v.Width, v.Height];
        }
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task OpenByDeepLinkWithoutSigningIn(
        string step, string route, string heading, string viewport, int width, int height)
    {
        Directory.CreateDirectory(StoryboardDir);
        var context = await fixture.NewContextAsync(width, height);
        var page = await context.NewPageAsync();
        try
        {
            // Commit, not Load: the render-blocking Google Fonts link can stall Load in CI.
            var response = await page.GotoAsync(route, new() { WaitUntil = WaitUntilState.Commit });
            response!.Status.Should().Be(200, $"{route} must be publicly routable");

            await page.Locator("h1", new() { HasTextString = heading })
                .WaitForAsync(new() { Timeout = GameFlow.WasmTimeoutMs });

            var overflow = await page.EvaluateAsync<int>(
                "() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
            overflow.Should().BeLessThanOrEqualTo(0, $"{route} must not scroll sideways at {viewport}");

            var path = Path.Join(StoryboardDir, $"{step}-{viewport}.png");
            await page.ScreenshotAsync(new() { Path = path, FullPage = true });
            File.Exists(path).Should().BeTrue();
        }
        finally
        {
            await context.CloseAsync();
        }
    }
}
