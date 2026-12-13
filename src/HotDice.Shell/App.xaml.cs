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
		var window = new Window(CreateFirstPage()) { Title = "HotDice.Shell" };
		// #419 — background/foreground reaches the game page only through the bridge.
		_lifecycle.Attach(window);
		return window;
	}

	private static Page CreateFirstPage()
	{
#if ANDROID
		// #416 — below the supported System WebView (WebViewSupport.MinimumChromiumMajor) Blazor
		// hangs on "Loading...". Decide before the BlazorWebView (MainPage) is ever built, and show
		// a native "please update" page instead. The web site and iOS never reach this.
		if (!WebViewGate.IsSupported())
			return new WebViewUpdateRequiredPage();
#endif
		return new MainPage();
	}
}
