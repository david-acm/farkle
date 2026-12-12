using System.IO;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace HotDice.SpaTests.Architecture;

// Issue #419 — the shell is not built by these suites, so this guards its wiring at source level:
// every window the shell creates must be handed to the lifecycle bridge, and the bridge must raise
// the root-level AppLifecycleSignal rather than drive a GameSessionLifecycle itself (resolved at the
// root it would drive a different hub than the one the game page, in the WebView's scope, uses).
public class ShellLifecycleShould
{
  [Fact]
  public void AttachTheLifecycleBridge_ToEveryWindowTheShellCreates()
  {
    var createWindow = Regex.Match(ReadRepoFile("src/HotDice.Shell/App.xaml.cs"),
      @"override\s+Window\s+CreateWindow\([^)]*\)\s*\{(?<body>.*?)\n\t?\s*\}", RegexOptions.Singleline);

    createWindow.Success.Should().BeTrue("App must override CreateWindow");
    createWindow.Groups["body"].Value.Should().MatchRegex(@"\.Attach\(\s*window\s*\)",
      "the bridge must be attached to the window CreateWindow returns");
  }

  [Fact]
  public void RaiseTheAppWideSignal_FromTheBridge()
  {
    var bridge = ReadRepoFile("src/HotDice.Shell/Lifecycle/MauiAppLifecycleBridge.cs");

    bridge.Should().Contain("AppLifecycleSignal");
    bridge.Should().NotContain("GameSessionLifecycle lifecycle",
      "a root-scoped lifecycle would drive another hub than the page's");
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
