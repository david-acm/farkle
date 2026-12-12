namespace HotDice.Client.Realtime;

/// <summary>Raises a <see cref="Func{Task}"/> event so that every listener is awaited.</summary>
/// <remarks>
/// Invoking a multicast <see cref="Func{Task}"/> directly returns only the last listener's task, so
/// earlier listeners would run unobserved. Listeners are awaited one after the other, in
/// subscription order.
/// </remarks>
public static class AsyncEvent
{
    public static async Task InvokeAllAsync(Func<Task>? handlers)
    {
        if (handlers is null) return;
        foreach (var listener in handlers.GetInvocationList().Cast<Func<Task>>())
            await listener();
    }
}
