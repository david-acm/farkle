using HotDice.Client.Platform;

namespace HotDice.Client.Tests.Platform;

/// <summary>
/// #416 — the Android shell refuses to boot Blazor on a System WebView below the supported floor.
/// The decision is made from the WebView's own user agent, so these pin the parsing and the
/// threshold; the wiring (Android only, before Blazor) is guarded by <see cref="WebViewFloorWiringShould"/>.
/// </summary>
public class WebViewSupportShould
{
    // Real user agents: the API 31 emulator image (Chromium 91, the one that hung on "Loading...")
    // and the API 34 image CI's per-PR gate runs on (Chromium 113, proven to work).
    private const string Api31WebView =
        "Mozilla/5.0 (Linux; Android 12; sdk_gphone64_x86_64 Build/SE1A.220203.002.A1; wv) AppleWebKit/537.36 " +
        "(KHTML, like Gecko) Version/4.0 Chrome/91.0.4472.114 Mobile Safari/537.36";
    private const string Api34WebView =
        "Mozilla/5.0 (Linux; Android 14; sdk_gphone64_x86_64 Build/UE1A.230829.036.A1; wv) AppleWebKit/537.36 " +
        "(KHTML, like Gecko) Version/4.0 Chrome/113.0.5672.136 Mobile Safari/537.36";

    [Fact]
    public void PutTheFloorAtChromium113()
    {
        WebViewSupport.MinimumChromiumMajor.Should().Be(113);
    }

    [Theory]
    [InlineData(Api31WebView, 91)]
    [InlineData(Api34WebView, 113)]
    [InlineData("Mozilla/5.0 (Linux; Android 15; wv) Chrome/131.0.6778.39 Mobile Safari/537.36", 131)]
    public void ReadTheChromiumMajorVersionFromTheUserAgent(string userAgent, int expected)
    {
        WebViewSupport.ChromiumMajor(userAgent).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/15E148")]
    [InlineData("Chrome/")]
    [InlineData("Chrome/abc")]
    public void ReportNoVersionWhenTheUserAgentNamesNoChromium(string? userAgent)
    {
        WebViewSupport.ChromiumMajor(userAgent).Should().BeNull();
    }

    [Theory]
    [InlineData(Api31WebView, false)]
    [InlineData("Mozilla/5.0 (Linux; Android 12; wv) Chrome/112.0.5615.136 Mobile Safari/537.36", false)]
    [InlineData(Api34WebView, true)]
    [InlineData("Mozilla/5.0 (Linux; Android 15; wv) Chrome/131.0.6778.39 Mobile Safari/537.36", true)]
    public void SupportOnlyAWebViewAtOrAboveTheFloor(string userAgent, bool expected)
    {
        WebViewSupport.IsSupported(userAgent).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("SomeOtherEngine/1.0")]
    public void NotLockOutAWebViewWhoseVersionItCannotRead(string? userAgent)
    {
        // An unreadable version is not evidence of an old one: blocking it could lock out a working
        // device, while letting it through costs at most the old "Loading..." behaviour.
        WebViewSupport.IsSupported(userAgent).Should().BeTrue();
    }

    [Fact]
    public void LinkToTheAndroidSystemWebViewListing()
    {
        WebViewSupport.PlayStoreAppUri.Should().Be(new Uri("market://details?id=com.google.android.webview"));
        WebViewSupport.PlayStoreWebUri.Should().Be(
            new Uri("https://play.google.com/store/apps/details?id=com.google.android.webview"));
    }
}
