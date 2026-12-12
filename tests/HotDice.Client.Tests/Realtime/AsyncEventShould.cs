using HotDice.Client.Realtime;

namespace HotDice.Client.Tests.Realtime;

/// <summary>
/// A multicast <see cref="Func{Task}"/> invoked directly awaits only its last listener; the hub's
/// Reconnected event must await every listener, one after the other.
/// </summary>
public class AsyncEventShould
{
    [Fact]
    public async Task AwaitEveryListenerInSubscriptionOrder()
    {
        var calls = new List<string>();
        var first = new TaskCompletionSource();
        Func<Task>? handlers = null;
        handlers += async () => { await first.Task; calls.Add("first"); };
        handlers += () => { calls.Add("second"); return Task.CompletedTask; };

        var raising = AsyncEvent.InvokeAllAsync(handlers);
        calls.Should().BeEmpty("the second listener waits for the first to finish");
        first.SetResult();
        await raising;

        calls.Should().Equal("first", "second");
    }

    [Fact]
    public async Task DoNothingWithoutListeners()
    {
        var raising = () => AsyncEvent.InvokeAllAsync(null);

        await raising.Should().NotThrowAsync();
    }
}
