using HotDice.Client.Platform;

namespace HotDice.Shell;

/// <summary>
/// #416 — shown instead of the game when the device's Android System WebView is below
/// <see cref="WebViewSupport.MinimumChromiumMajor"/>. A plain native page: it hosts no WebView, so
/// Blazor never starts. Short enough to fit the smallest supported phone without scrolling, and it
/// has no ScrollView. Coloured like the app bar (HotDiceTheme) so it reads as part of the app.
/// </summary>
internal sealed class WebViewUpdateRequiredPage : ContentPage
{
    private static readonly Color Background = Color.FromArgb("#050510");
    private static readonly Color Yellow = Color.FromArgb("#FFE600");
    private static readonly Color Text = Color.FromArgb("#E8E8FF");

    public WebViewUpdateRequiredPage()
    {
        var installed = WebViewSupport.ChromiumMajor(WebViewGate.UserAgent());
        BackgroundColor = Background;
        SafeAreaEdges = new SafeAreaEdges(SafeAreaRegions.Container);

        var openStore = new Button
        {
            Text = "Open Play Store",
            BackgroundColor = Yellow,
            TextColor = Background,
            FontAttributes = FontAttributes.Bold,
            CornerRadius = 8,
            HorizontalOptions = LayoutOptions.Fill,
            AutomationId = "webview-update-open-store",
        };
        openStore.Clicked += async (_, _) => await OpenListingAsync();

        Content = new VerticalStackLayout
        {
            Padding = new Thickness(28),
            Spacing = 16,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = "HotDice", TextColor = Yellow, FontSize = 32, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center },
                new Label
                {
                    Text = "Please update Android System WebView",
                    TextColor = Text, FontSize = 22, FontAttributes = FontAttributes.Bold,
                    HorizontalTextAlignment = TextAlignment.Center,
                    AutomationId = "webview-update-required",
                },
                new Label
                {
                    Text = "HotDice runs inside Android System WebView. The version on this device"
                         + (installed is { } v ? $" (Chromium {v})" : "")
                         + $" is too old. Update it to version {WebViewSupport.MinimumChromiumMajor} or newer from the Play Store, then reopen HotDice.",
                    TextColor = Text, FontSize = 16, HorizontalTextAlignment = TextAlignment.Center,
                },
                openStore,
            },
        };
    }

    private static async Task OpenListingAsync()
    {
        if (!await Launcher.TryOpenAsync(WebViewSupport.PlayStoreAppUri))
            await Launcher.TryOpenAsync(WebViewSupport.PlayStoreWebUri);
    }
}
