using FluentAssertions;
using OpenQA.Selenium.Appium;

namespace HotDice.DeviceTests;

/// <summary>
/// Measures, in the WebView, whether the page scrolls at a step of the happy path (#425). Every game
/// screen must fit the viewport (CLAUDE.md's no-scroll rule); a screenshot can't show that, because
/// it is clipped to the screen. Measurements are collected per step and asserted together, so a
/// single device run reports every step that overflowed, and are written to the diagnostics dir.
/// </summary>
public sealed class NoScrollProbe(AppiumDriver driver, UITestConfig config)
{
    private readonly List<string> _overflows = [];
    private readonly List<string> _log = [];

    public void Measure(string step)
    {
        var m = (IDictionary<string, object>)driver.ExecuteScript(
            """
            const s = document.scrollingElement || document.documentElement;
            return { sh: s.scrollHeight, ih: window.innerHeight, sw: s.scrollWidth, iw: window.innerWidth };
            """)!;
        long Get(string k) => Convert.ToInt64(m[k]);
        var (sh, ih, sw, iw) = (Get("sh"), Get("ih"), Get("sw"), Get("iw"));

        var line = $"{step}: scrollHeight {sh} / innerHeight {ih}, scrollWidth {sw} / innerWidth {iw}";
        _log.Add(line);
        if (sh > ih || sw > iw) _overflows.Add(line);
    }

    public void AssertNothingScrolled()
    {
        File.WriteAllLines(Path.Combine(config.DiagnosticsDir, $"{config.Platform}-layout.txt"), _log);
        _overflows.Should().BeEmpty("no game screen may scroll on the device (CLAUDE.md no-scroll rule)");
    }
}
