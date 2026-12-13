using HotDice.Shell.Lifecycle;

namespace HotDice.Shell;

public partial class App : Application
{
    private readonly MauiAppLifecycleBridge _lifecycle;

    public App(MauiAppLifecycleBridge lifecycle)
    {
        InitializeComponent();
        _lifecycle = lifecycle;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new MainPage()) { Title = "HotDice.Shell" };
        // #419 — background/foreground reaches the game page only through the bridge.
        _lifecycle.Attach(window);
        return window;
    }
}
