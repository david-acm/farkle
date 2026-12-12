using HotDice.Client.Realtime;

namespace HotDice.Client.Lifecycle;

/// <summary>
/// The app-wide "went to the background" / "came back" signal (#419).
/// </summary>
/// <remarks>
/// One instance for the whole app (a root singleton). The MAUI shell raises it from its window
/// events; each game page listens and drives its own <see cref="GameSessionLifecycle"/>. The split
/// matters because the shell's window lives at the root of the container while the page, its hub
/// and its lifecycle live in the BlazorWebView's scope — a lifecycle resolved at the root would
/// reconnect a hub nobody listens to. On the web nothing raises it, so a browser behaves as before.
/// </remarks>
public sealed class AppLifecycleSignal
{
    public event Func<Task>? Backgrounded;

    public event Func<Task>? Foregrounded;

    public Task RaiseBackgroundedAsync() => AsyncEvent.InvokeAllAsync(Backgrounded);

    public Task RaiseForegroundedAsync() => AsyncEvent.InvokeAllAsync(Foregrounded);
}
