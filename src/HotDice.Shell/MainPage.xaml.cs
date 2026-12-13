namespace HotDice.Shell;

public partial class MainPage : ContentPage
{
    public MainPage()
    {
        InitializeComponent();

#if ANDROID
        // #425 — .NET 10 MAUI pages are edge to edge by default, and the Android WebView reports
        // every env(safe-area-inset-*) as 0, so the app bar was drawn under the status bar with
        // nothing in the CSS to pad it by. Keep the page out of the system bars natively instead;
        // the strip behind the status bar (and the gesture/navigation bar) is painted the app bar's
        // colour (HotDiceTheme.AppbarBackground) so it reads as part of it. iOS stays edge to edge:
        // there the app bar carries env(safe-area-inset-top) itself (#420).
        SafeAreaEdges = new SafeAreaEdges(SafeAreaRegions.Container);
        BackgroundColor = Color.FromArgb("#050510");
#endif
    }
}
