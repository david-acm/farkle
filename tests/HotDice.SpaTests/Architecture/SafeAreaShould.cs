using System.IO;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace HotDice.SpaTests.Architecture;

// Issue #415 — on iOS the MAUI shell's WebView runs edge to edge (viewport-fit=cover), so the
// status bar overlaps the top of the page. The fixed MudBlazor app bar sat at top:0 and was drawn
// under the status bar. Every element positioned from the top of the viewport must therefore add
// env(safe-area-inset-top).
//
// The web site must not change: its viewport meta has no viewport-fit=cover, so every
// env(safe-area-inset-*) there resolves to 0 and the shared rules below compute exactly as before.
// The MudBlazor overrides live in the shell's own app.css, which the web never loads.
public class SafeAreaShould
{
  private const string InsetTop = @"env\(\s*safe-area-inset-top";

  [Fact]
  public void LetTheShellWebViewReportTheSafeAreaInsets() =>
    ViewportMeta(ReadRepoFile("src/HotDice.Shell/wwwroot/index.html"))
      .Should().Contain("viewport-fit=cover",
        "without it WKWebView reports every env(safe-area-inset-*) as 0");

  [Fact]
  public void KeepTheWebViewportFreeOfSafeAreaInsets() =>
    ViewportMeta(ReadRepoFile("src/WebApp/Components/App.razor"))
      .Should().NotContain("viewport-fit",
        "the shared env(safe-area-inset-*) offsets must stay 0 on the web site");

  [Fact]
  public void PadTheShellAppBarBelowTheStatusBar() =>
    Rule(ShellCss(), @"\.mud-appbar\.mud-appbar-fixed-top")
      .Should().MatchRegex(@"padding-top:\s*" + InsetTop);

  [Fact]
  public void PushTheShellMainContentBelowTheTallerAppBar()
  {
    // MainLayout's mt-16 is MudBlazor's `.mt-16 { margin-top: 4rem !important }`, and index.html
    // loads MudBlazor.min.css AFTER app.css. An equally specific `!important` override therefore
    // loses the cascade (seen on the iOS simulator in #420's first device run: the header row slid
    // under the app bar), so the override must be !important AND more specific than one class.
    var m = Regex.Match(ShellCss(),
      @"(?<selector>[^{}]+)\{(?<body>[^}]*margin-top:\s*calc\(\s*4rem\s*\+\s*" + InsetTop + @"[^}]*)\}");
    m.Success.Should().BeTrue("expected a rule adding the inset to the main content's 4rem margin");

    m.Groups["body"].Value.Should().Contain("!important");
    var selector = m.Groups["selector"].Value.Trim();
    selector.Should().Contain(".mud-main-content");
    Regex.Matches(selector, @"\.[\w-]+").Count.Should().BeGreaterThan(1,
      $"'{selector}' must outrank MudBlazor's later-loaded single-class .mt-16 rule");
  }

  [Fact]
  public void DropTheClippedShellDrawerBelowTheTallerAppBar() =>
    Rule(ShellCss(), @"\.mud-drawer-fixed\.mud-drawer-clipped-always")
      .Should().MatchRegex(@"margin-top:\s*" + InsetTop);

  [Fact]
  public void NotReserveTheStatusBarInFlowInTheShell() =>
    // The MAUI template's sticky spacer pushed the page content down a second time; the fixed
    // app bar now carries the inset itself.
    ReadRepoFile("src/HotDice.Shell/wwwroot/index.html")
      .Should().NotContain("status-bar-safe-area");

  [Theory]
  [InlineData("src/HotDice.Ui/Pages/Game/Game.razor.css", @"\.play-area")]
  [InlineData("src/HotDice.Ui/Pages/GameHistory.razor.css", @"\.history-page")]
  public void FitViewportHighScreensUnderTheInsetAppBar(string file, string selector) =>
    Rule(ReadRepoFile(file), selector)
      .Should().MatchRegex(@"height:\s*calc\(\s*100dvh\s*-\s*6rem\s*-\s*" + InsetTop + @"\s*,\s*0px\s*\)\s*\)",
        "the screen must still fit the viewport (no scroll) once the app bar grows by the inset");

  [Fact]
  public void KeepTheFeedbackIconInsideTheInsetAppBar()
  {
    var css = ReadRepoFile("src/HotDice.Ui/Layout/FeedbackWidget.razor.css");

    Regex.Matches(css, @"\.feedback-widget\s*\{[^}]*\}")
      .Select(m => m.Value)
      .Where(rule => rule.Contains("top:"))
      .Should().NotBeEmpty()
      .And.OnlyContain(rule => Regex.IsMatch(rule, @"top:\s*calc\([^;]*" + InsetTop + @"\s*,\s*0px\s*\)"),
        "the icon floats over the app bar, so it must move down with it");
  }

  // Issue #425 — the Android WebView reports every env(safe-area-inset-*) as 0, so the CSS above
  // has nothing to pad by, while .NET 10 MAUI's ContentPage defaults to edge to edge
  // (SafeAreaEdges.None) and Android 15+ enforces edge to edge. The Android head must therefore
  // keep the page (and the WebView in it) out of the system bars natively; iOS must stay edge to
  // edge, or its app bar would be pushed down twice (native padding + the CSS inset).
  [Fact]
  public void KeepTheAndroidShellPageOutOfTheSystemBars()
  {
    var code = ReadRepoFile("src/HotDice.Shell/MainPage.xaml.cs");
    var android = Regex.Match(code, @"#if ANDROID\b(?<body>.*?)#endif", RegexOptions.Singleline);

    android.Success.Should().BeTrue("the system-bar padding must be Android-only");
    android.Groups["body"].Value.Should().MatchRegex(@"SafeAreaEdges\s*=\s*new\s+SafeAreaEdges\(\s*SafeAreaRegions\.Container\s*\)");
    code.Remove(android.Index, android.Length).Should().NotContain("SafeAreaEdges",
      "iOS must stay edge to edge: its app bar already carries env(safe-area-inset-top)");
    ReadRepoFile("src/HotDice.Shell/MainPage.xaml").Should().NotContain("SafeAreaEdges",
      "a XAML value would apply to iOS as well");
  }

  [Fact]
  public void KeepTheAndroidStatusBarIconsLegibleOverTheDarkAppBarColour()
  {
    // The strip under the status bar is now the native page, painted the app bar's colour, so the
    // status-bar icons must be light (the default light theme draws dark icons).
    ReadRepoFile("src/HotDice.Shell/MainPage.xaml.cs")
      .Should().Contain("#050510", "the strip should match HotDiceTheme's AppbarBackground");
    ReadRepoFile("src/HotDice.Shell/Platforms/Android/MainActivity.cs")
      .Should().MatchRegex(@"AppearanceLightStatusBars\s*=\s*false");
  }

  [Fact]
  public void PaintTheAndroidStatusBarTheAppBarColour()
  {
    // Below Android 15 the status bar is opaque and drawn in the theme's colour (the MAUI template's
    // purple), so the page colour never shows behind it (#427's first device run). Paint it the
    // app bar's colour (HotDiceTheme.AppbarBackground).
    var activity = ReadRepoFile("src/HotDice.Shell/Platforms/Android/MainActivity.cs");
    activity.Should().MatchRegex(@"SetStatusBarColor\(\s*AppBarColour\s*\)");
    activity.Should().MatchRegex(@"AppBarColour\s*=\s*Android\.Graphics\.Color\.ParseColor\(""#050510""\)");
  }

  private static string ShellCss() => ReadRepoFile("src/HotDice.Shell/wwwroot/app.css");

  private static string ViewportMeta(string html)
  {
    var m = Regex.Match(html, @"<meta\s+name=""viewport""[^>]*>");
    m.Success.Should().BeTrue("expected a viewport meta tag");
    return m.Value;
  }

  private static string Rule(string css, string selectorPattern)
  {
    var m = Regex.Match(css, selectorPattern + @"\b[^{]*\{(?<body>[^}]*)\}");
    m.Success.Should().BeTrue($"expected a rule for /{selectorPattern}/");
    return m.Groups["body"].Value;
  }

  private static string ReadRepoFile(string relativePath)
  {
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
    {
      var candidate = Path.Join(dir.FullName, relativePath);
      if (File.Exists(candidate)) return File.ReadAllText(candidate);
    }

    throw new FileNotFoundException($"Could not locate {relativePath} from {AppContext.BaseDirectory}");
  }
}
