using OpenQA.Selenium;
using OpenQA.Selenium.Appium;
using OpenQA.Selenium.Appium.Android;
using OpenQA.Selenium.Appium.Enums;
using OpenQA.Selenium.Appium.iOS;

namespace HotDice.DeviceTests;

/// <summary>
/// Builds the Appium driver for the target platform and switches it into the app's WebView
/// context, so all element location is ordinary CSS/XPath against the live Blazor DOM (ADR 0011).
/// Also carries the small polling + WebView-context helpers the happy path needs (kept here so the
/// test reads as a flow, not as plumbing). No Selenium.Support dependency — the waits are a plain
/// poll loop.
/// </summary>
internal static class DeviceDriver
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PollInterval   = TimeSpan.FromMilliseconds(300);

    // WASM inside a cold WebView can take a while to hydrate on a low-end emulator.
    public static readonly TimeSpan HydrationTimeout = TimeSpan.FromSeconds(120);

    // Creating an iOS session includes building WebDriverAgent on a cold runner (see Create).
    // Measured on the hosted runner: 601.7 s from request to session, of which 324 s was the agent
    // build — a 10-minute limit lost by under two seconds. Twenty leaves real headroom.
    private static readonly TimeSpan IosSessionTimeout = TimeSpan.FromMinutes(20);

    public static AppiumDriver Create(UITestConfig config)
    {
        var options = new AppiumOptions
        {
            PlatformName   = config.IsAndroid ? "Android" : "iOS",
            AutomationName = config.IsAndroid ? "UiAutomator2" : "XCUITest",
            App            = config.AppPath,
        };

        if (config.Udid is { Length: > 0 } udid)
            options.AddAdditionalAppiumOption(MobileCapabilityType.Udid, udid);

        if (config.IsAndroid)
        {
            options.AddAdditionalAppiumOption(AndroidMobileCapabilityType.AutoGrantPermissions, true);
            // The Hybrid app hosts a WebView; make sure Appium can see it and screenshot the web layer.
            options.AddAdditionalAppiumOption("ensureWebviewsHavePages", true);
            options.AddAdditionalAppiumOption("nativeWebScreenshot", true);
            // Automating the WebView needs a Chromedriver matching the System WebView's Chromium
            // version, which isn't bundled. Let Appium fetch the right one on demand (the server must
            // also allow the insecure feature — see the wrapper's `--allow-insecure`).
            options.AddAdditionalAppiumOption("chromedriverAutodownload", true);
            options.AddAdditionalAppiumOption("newCommandTimeout", 300);
            return new AndroidDriver(config.AppiumServerUri, options, DefaultTimeout);
        }

        options.AddAdditionalAppiumOption(IOSMobileCapabilityType.BundleId, config.BundleId);
        options.AddAdditionalAppiumOption("newCommandTimeout", 300);
        // The first session on a fresh machine compiles WebDriverAgent with xcodebuild, which takes
        // minutes on a CI runner — far beyond the driver's 60 s default. Give the build and the
        // first connection room, and put xcodebuild's output in the Appium log so a WDA failure is
        // diagnosable from the artifact alone.
        options.AddAdditionalAppiumOption("wdaLaunchTimeout", (int)IosSessionTimeout.TotalMilliseconds);
        options.AddAdditionalAppiumOption("wdaConnectionTimeout", (int)IosSessionTimeout.TotalMilliseconds);
        options.AddAdditionalAppiumOption("showXcodeLog", true);
        // The simulator is booted without a window (CI has no display to show one on). Without this
        // the driver "restarts it with the Simulator window visible" — 3.5 minutes on the hosted
        // runner, and it kills the screen recording that was already attached to the device.
        options.AddAdditionalAppiumOption("isHeadless", true);
        // Start an agent that was compiled ahead of time, when there is one (see UITestConfig).
        if (config.WdaDerivedDataPath is { } wdaDerivedData)
        {
            options.AddAdditionalAppiumOption("usePrebuiltWDA", true);
            options.AddAdditionalAppiumOption("derivedDataPath", wdaDerivedData);
        }

        // The WKWebView registers with the Web Inspector a beat after launch; let the driver wait
        // for it rather than report an empty context list on the first ask.
        options.AddAdditionalAppiumOption("webviewConnectTimeout", 20_000);
        // A system alert over the app would hide the WebView from the happy path.
        options.AddAdditionalAppiumOption("autoAcceptAlerts", true);
        // The HTTP timeout must cover session creation (the WDA build above), so it is far longer
        // than Android's; ordinary commands still return in milliseconds.
        return new IOSDriver(config.AppiumServerUri, options, IosSessionTimeout);
    }

    /// <summary>
    /// Types into a text field. On iOS, Appium synthesises the keystrokes in JavaScript rather than
    /// through the system keyboard, and the events a framework binds to are not guaranteed to fire —
    /// so after typing, make sure the field holds the text and announce it with the <c>input</c> /
    /// <c>change</c> events Blazor listens for. Android's Chromedriver sends real key events and
    /// needs none of this.
    /// </summary>
    public static void TypeInto(this AppiumDriver driver, IWebElement element, string text, UITestConfig config)
    {
        element.SendKeys(text);
        if (!config.IsIos) return;

        driver.ExecuteScript(
            """
            const el = arguments[0], text = arguments[1];
            if (el.value !== text) {
              Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(el, text);
            }
            el.dispatchEvent(new Event('input', { bubbles: true }));
            el.dispatchEvent(new Event('change', { bubbles: true }));
            """,
            element, text);
    }

    /// <summary>
    /// Polls the driver's contexts until a WEBVIEW context appears, then selects it. The cold app
    /// creates its WebView a beat after launch, so this is retried up to the hydration timeout.
    /// </summary>
    public static void SwitchToWebView(this AppiumDriver driver)
    {
        var deadline = DateTime.UtcNow + HydrationTimeout;
        while (DateTime.UtcNow < deadline)
        {
            var webview = driver.Contexts.FirstOrDefault(c => c.Contains("WEBVIEW", StringComparison.OrdinalIgnoreCase));
            if (webview is not null)
            {
                // The context can be listed a moment before it is attachable (iOS reports the page
                // while the Web Inspector is still connecting), so a failed switch is retried
                // until the deadline rather than failing the run on the first attempt.
                try
                {
                    driver.Context = webview;
                    return;
                }
                catch (WebDriverException) when (DateTime.UtcNow < deadline) { }
            }

            Thread.Sleep(PollInterval);
        }

        throw new WebDriverException(
            $"No WEBVIEW context appeared within {HydrationTimeout.TotalSeconds:N0}s. " +
            $"Contexts seen: {string.Join(", ", driver.Contexts)}. " +
            "A blank/absent WebView is the #1 Hybrid store-rejection risk (docs/mobile-strategy.md).");
    }

    // ── small poll helpers (no Selenium.Support) ─────────────────────────
    public static IWebElement WaitForVisible(this AppiumDriver driver, By by, TimeSpan? timeout = null) =>
        Wait(driver, by, e => e.Displayed, timeout);

    public static IWebElement WaitForEnabled(this AppiumDriver driver, By by, TimeSpan? timeout = null) =>
        Wait(driver, by, e => e.Displayed && e.Enabled, timeout);

    public static int Count(this AppiumDriver driver, By by) => driver.FindElements(by).Count;

    public static bool Exists(this AppiumDriver driver, By by, TimeSpan? timeout = null)
    {
        try { Wait(driver, by, e => e.Displayed, timeout); return true; }
        catch (WebDriverException) { return false; }
    }

    /// <summary>Waits until the browsing context URL matches <paramref name="predicate"/>, returns it.</summary>
    public static string WaitForUrl(this AppiumDriver driver, Func<string, bool> predicate, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? HydrationTimeout);
        while (DateTime.UtcNow < deadline)
        {
            var url = driver.Url;
            if (predicate(url)) return url;
            Thread.Sleep(PollInterval);
        }

        throw new WebDriverException($"URL did not match within timeout. Last URL: {driver.Url}");
    }

    private static IWebElement Wait(AppiumDriver driver, By by, Func<IWebElement, bool> ready, TimeSpan? timeout)
    {
        var deadline = DateTime.UtcNow + (timeout ?? DefaultTimeout);
        WebDriverException? last = null;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var el = driver.FindElement(by);
                if (ready(el)) return el;
            }
            catch (WebDriverException ex) { last = ex; }
            Thread.Sleep(PollInterval);
        }

        throw new WebDriverException($"Timed out waiting for {by} to be ready.", last);
    }
}
