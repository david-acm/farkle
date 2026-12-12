using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.View;

namespace HotDice.Shell;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    // HotDiceTheme.AppbarBackground — the system bars read as part of the app bar (#425).
    private static readonly Android.Graphics.Color AppBarColour = Android.Graphics.Color.ParseColor("#050510");

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        if (Window is not { } window) return;

        // Below Android 15 the system bars are opaque and drawn in the theme's colour (the MAUI
        // template's purple); from 15 on they are transparent and MainPage's background shows
        // through, and these setters are deprecated no-ops.
        if (!OperatingSystem.IsAndroidVersionAtLeast(35))
        {
#pragma warning disable CA1422, CS0618 // obsolete from API 35, where it no longer has an effect
            window.SetStatusBarColor(AppBarColour);
            window.SetNavigationBarColor(AppBarColour);
#pragma warning restore CA1422, CS0618
        }

        // Light icons over that dark colour; the default light theme would draw them dark.
        if (WindowCompat.GetInsetsController(window, window.DecorView) is { } bars)
        {
            bars.AppearanceLightStatusBars = false;
            bars.AppearanceLightNavigationBars = false;
        }
    }
}
