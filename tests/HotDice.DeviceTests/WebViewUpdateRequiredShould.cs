using FluentAssertions;
using OpenQA.Selenium;
using OpenQA.Selenium.Appium;
using Xunit;

namespace HotDice.DeviceTests;

/// <summary>
/// #416 — on an Android System WebView below the supported floor (Chromium 113) the app must show a
/// native "please update Android System WebView" page instead of hanging on "Loading...". Run by the
/// nightly's older-OS cell (API 31, Chromium 91) with <c>UITEST_SCENARIO=webview-update</c>; it skips
/// otherwise, and the happy path covers devices at or above the floor.
///
/// The page is native (no WebView), so it is located in the NATIVE_APP context by its text, and the
/// absence of any WEBVIEW context is the proof that Blazor never started.
/// </summary>
public sealed class WebViewUpdateRequiredShould
{
    public const string Scenario = "webview-update";

    private static readonly By Heading = By.XPath("//*[contains(@text, 'update Android System WebView')]");
    private static readonly By OpenStore = By.XPath(
        "//*[contains(translate(@text, 'OPENLAYSTR', 'openlaystr'), 'open play store')]");

    [SkippableFact]
    public void ShowTheUpdateMessageInsteadOfStartingBlazor()
    {
        Skip.IfNot(UITestConfig.IsConfigured && UITestConfig.ScenarioFromEnvironment() == Scenario,
            $"Runs only with UITEST_SCENARIO={Scenario} on a device below the WebView floor.");

        var config = UITestConfig.FromEnvironment();
        Skip.IfNot(config.IsAndroid, "The WebView floor applies to Android only.");

        var driver = DeviceDriver.Create(config);
        var evidence = new Evidence(driver, config);
        try
        {
            driver.Context = "NATIVE_APP";
            driver.WaitForVisible(Heading, DeviceDriver.HydrationTimeout)
                .Should().NotBeNull("below the floor the app must explain the WebView needs updating");
            driver.WaitForVisible(OpenStore)
                .Should().NotBeNull("the message links to the Android System WebView listing");
            evidence.Capture("webview-update-required");

            // Hold a beat so a WebView that was (wrongly) created would have registered by now.
            Thread.Sleep(TimeSpan.FromSeconds(3));
            driver.Contexts.Should().NotContain(c => c.Contains("WEBVIEW", StringComparison.OrdinalIgnoreCase),
                "the app must not start a WebView (and so Blazor) below the floor");
            evidence.Capture("webview-update-still-shown");
        }
        catch
        {
            evidence.Capture("failure");
            evidence.CapturePageSource("failure");
            throw;
        }
        finally
        {
            driver.Quit();
            driver.Dispose();
        }
    }
}
