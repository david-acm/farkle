using System.Text.RegularExpressions;
using HotDice.Client.Platform;

namespace HotDice.Client.Tests.Platform;

/// <summary>
/// #416 — source-level guards on HOW the WebView floor is wired, since the shell itself (a MAUI
/// head) is not unit-testable here (ADR 0010):
///   * the check runs before Blazor can start — it decides the window's first page, and the
///     BlazorWebView lives only in <c>MainPage</c>, which is never constructed below the floor;
///   * it is Android only — the web site and iOS never reach it;
///   * the floor has one home, <see cref="WebViewSupport.MinimumChromiumMajor"/>.
/// </summary>
public partial class WebViewFloorWiringShould
{
    private static readonly string Root = RepositoryRoot();
    private static string Read(string relative) => File.ReadAllText(Path.Join(Root, relative));

    private const string App = "src/HotDice.Shell/App.xaml.cs";
    private const string Gate = "src/HotDice.Shell/Platforms/Android/WebViewGate.cs";
    private const string UpdatePage = "src/HotDice.Shell/Platforms/Android/WebViewUpdateRequiredPage.cs";

    [Fact]
    public void DecideTheFirstPageBeforeTheBlazorPageIsBuilt()
    {
        var app = Read(App);
        var check = app.IndexOf("WebViewGate.IsSupported()", StringComparison.Ordinal);
        var blazorPage = app.IndexOf("new MainPage()", StringComparison.Ordinal);

        check.Should().BeGreaterThan(-1, "App must consult the WebView gate");
        blazorPage.Should().BeGreaterThan(check, "the gate must be consulted before the Blazor page is constructed");
        app.Should().Contain("new WebViewUpdateRequiredPage()", "below the floor the window gets the update page instead");
    }

    [Fact]
    public void RunTheCheckOnAndroidOnly()
    {
        var app = Read(App);
        var check = app.IndexOf("WebViewGate.IsSupported()", StringComparison.Ordinal);
        var ifAndroid = app.LastIndexOf("#if ANDROID", check, StringComparison.Ordinal);
        var endIf = app.IndexOf("#endif", check, StringComparison.Ordinal);

        ifAndroid.Should().BeGreaterThan(-1, "the check must sit inside #if ANDROID");
        app[ifAndroid..check].Should().NotContain("#endif", "the check must sit inside #if ANDROID");
        endIf.Should().BeGreaterThan(check);

        // Both gate files live under Platforms/Android, which only the Android head compiles.
        File.Exists(Path.Join(Root, Gate)).Should().BeTrue();
        File.Exists(Path.Join(Root, UpdatePage)).Should().BeTrue();
    }

    [Theory]
    [InlineData("src/WebApp")]
    [InlineData("src/WebApp.Client")]
    [InlineData("src/HotDice.Ui")]
    [InlineData("src/HotDice.Shell/Platforms/iOS")]
    public void LeaveTheWebSiteAndIosUntouched(string directory)
    {
        var offenders = SourceFiles(directory)
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\bWebView(Support|Gate|UpdateRequiredPage)\b"))
            .Select(f => Path.GetRelativePath(Root, f));

        offenders.Should().BeEmpty("the WebView floor applies to the Android shell only");
    }

    [Fact]
    public void ReadTheFloorFromItsOneConstant()
    {
        Read(Gate).Should().Contain("WebViewSupport.IsSupported(");
        var page = Read(UpdatePage);
        page.Should().Contain("WebViewSupport.MinimumChromiumMajor");
        page.Should().NotContain("BlazorWebView", "the update page must not start Blazor");

        var literals = SourceFiles("src")
            .Where(f => !f.EndsWith("WebViewSupport.cs", StringComparison.Ordinal))
            .Where(f => FloorLiteral().IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(Root, f));
        literals.Should().BeEmpty("the floor lives only in WebViewSupport.MinimumChromiumMajor");
    }

    [GeneratedRegex(@"\b113\b")]
    private static partial Regex FloorLiteral();

    private static IEnumerable<string> SourceFiles(string relative) =>
        Directory.EnumerateFiles(Path.Join(Root, relative), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".razor", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                     && !f.Contains($"{Path.DirectorySeparatorChar}Generated{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Join(dir.FullName, "HotDice.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("HotDice.sln not found above the test output directory");
    }
}
