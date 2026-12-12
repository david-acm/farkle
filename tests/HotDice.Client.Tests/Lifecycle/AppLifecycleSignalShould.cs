using HotDice.Client.Lifecycle;

namespace HotDice.Client.Tests.Lifecycle;

/// <summary>
/// The app-wide foreground/background signal (#419). The shell raises it from MAUI's window events at
/// the root of the app; each game page listens from its own BlazorWebView scope, so the page's own
/// hub is the one that reconnects.
/// </summary>
public class AppLifecycleSignalShould
{
    private readonly AppLifecycleSignal _signal = new();
    private readonly List<string>       _heard  = [];

    [Fact]
    public async Task TellEveryListener_WhenTheAppIsBackgrounded()
    {
        _signal.Backgrounded += () => Hear("first");
        _signal.Backgrounded += () => Hear("second");

        await _signal.RaiseBackgroundedAsync();

        _heard.Should().Equal("first", "second");
    }

    [Fact]
    public async Task TellEveryListener_WhenTheAppIsForegrounded()
    {
        _signal.Foregrounded += () => Hear("first");
        _signal.Foregrounded += () => Hear("second");

        await _signal.RaiseForegroundedAsync();

        _heard.Should().Equal("first", "second");
    }

    [Fact]
    public async Task KeepTheTwoDirectionsApart()
    {
        _signal.Backgrounded += () => Hear("backgrounded");
        _signal.Foregrounded += () => Hear("foregrounded");

        await _signal.RaiseForegroundedAsync();

        _heard.Should().Equal("foregrounded");
    }

    [Fact]
    public async Task DoNothing_WithNoListeners()
    {
        await _signal.RaiseBackgroundedAsync();
        await _signal.RaiseForegroundedAsync();

        _heard.Should().BeEmpty();
    }

    [Fact]
    public async Task StopTellingAListener_OnceItUnsubscribes()
    {
        Func<Task> listener = () => Hear("page");
        _signal.Foregrounded += listener;
        _signal.Foregrounded -= listener;

        await _signal.RaiseForegroundedAsync();

        _heard.Should().BeEmpty();
    }

    private Task Hear(string who)
    {
        _heard.Add(who);
        return Task.CompletedTask;
    }
}
