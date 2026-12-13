using Android.Webkit;
using HotDice.Client.Platform;

namespace HotDice.Shell;

/// <summary>
/// #416 — reads the System WebView's own user agent natively, before any WebView or Blazor exists,
/// and asks <see cref="WebViewSupport"/> whether it is at or above the supported floor.
/// </summary>
internal static class WebViewGate
{
    public static string? UserAgent()
    {
        try { return WebSettings.GetDefaultUserAgent(Android.App.Application.Context); }
        catch (Java.Lang.Exception) { return null; } // no WebView provider: let MainPage report it as before
    }

    public static bool IsSupported() => WebViewSupport.IsSupported(UserAgent());
}
