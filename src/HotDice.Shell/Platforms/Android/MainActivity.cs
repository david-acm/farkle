using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.View;

namespace HotDice.Shell;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // #425 — the system bars sit over the app bar's dark colour (MainPage), so draw their
        // icons light; the default light theme would draw them dark and near invisible.
        if (Window is { } window
            && WindowCompat.GetInsetsController(window, window.DecorView) is { } bars)
        {
            bars.AppearanceLightStatusBars = false;
            bars.AppearanceLightNavigationBars = false;
        }
    }
}
