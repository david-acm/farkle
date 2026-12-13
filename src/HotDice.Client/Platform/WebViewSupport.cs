using System.Globalization;
using System.Text.RegularExpressions;

namespace HotDice.Client.Platform;

/// <summary>
/// The oldest Android System WebView the app supports (#416). The Hybrid UI runs inside the
/// device's System WebView; on an old one (Chromium 91, the API 31 emulator image) Blazor never
/// gets past "Loading...". The floor is Chromium 113 — what CI's API 34 emulator ships and the
/// per-PR device happy path proves works. Below it the Android shell shows an "update Android
/// System WebView" page instead of starting Blazor. The web site and iOS are not affected: only the
/// Android head consults this.
/// </summary>
public static partial class WebViewSupport
{
    /// <summary>The minimum supported Chromium major version of the Android System WebView.</summary>
    public const int MinimumChromiumMajor = 113;

    /// <summary>The Play Store listing for "Android System WebView" (opens the Play Store app).</summary>
    public static readonly Uri PlayStoreAppUri = new("market://details?id=com.google.android.webview");

    /// <summary>The same listing on the web, for a device without the Play Store app.</summary>
    public static readonly Uri PlayStoreWebUri =
        new("https://play.google.com/store/apps/details?id=com.google.android.webview");

    /// <summary>The Chromium major version named by a WebView user agent (<c>Chrome/NNN.…</c>), or null.</summary>
    public static int? ChromiumMajor(string? userAgent)
    {
        if (string.IsNullOrEmpty(userAgent)) return null;
        var match = ChromeToken().Match(userAgent);
        return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            ? major
            : null;
    }

    /// <summary>
    /// True unless the user agent names a Chromium older than the floor. An unreadable version is
    /// not evidence of an old one, so it is let through rather than locking out a working device.
    /// </summary>
    public static bool IsSupported(string? userAgent) =>
        ChromiumMajor(userAgent) is not { } major || major >= MinimumChromiumMajor;

    [GeneratedRegex(@"\bChrome/(\d{1,5})\b", RegexOptions.CultureInvariant)]
    private static partial Regex ChromeToken();
}
