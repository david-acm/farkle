namespace HotDice.Client.Realtime;

/// <summary>
/// Runs snapshot reads one at a time; a trigger that arrives while a read is in flight joins the
/// next read for the same game instead of starting its own (#422).
/// </summary>
/// <remarks>
/// Page load, the hub connect, an automatic reconnect and an app resume can each ask for a fresh
/// snapshot, often together. Overlapping reads complete in any order, so the slowest — possibly the
/// oldest — used to win. Joining the read already in flight is not enough either: it may have
/// started before the gap the new trigger is there to heal. So a trigger waits for the read in
/// flight and then shares one follow-up read with every trigger that arrived meanwhile: at most one
/// read runs, and every caller gets a result read after it asked.
/// </remarks>
public sealed class SerialSnapshotReads<TKey, T> where TKey : notnull
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly object _gate = new();
    private readonly Dictionary<TKey, Shared> _byKey = [];

    // Reads are shared only between triggers for the same key (the game): a trigger for another
    // game — the player navigated away while a read was in flight — waits its turn and reads its own.
    private sealed class Shared
    {
        public long Requested;   // tickets handed out for this key, one per call
        public long ServedUpTo;  // every ticket up to this one has a result read after it was issued
        public T Latest = default!;
    }

    public async Task<T> ReadAsync(TKey key, Func<Task<T>> read)
    {
        Shared shared;
        long ticket;
        lock (_gate)
        {
            if (!_byKey.TryGetValue(key, out shared!)) _byKey[key] = shared = new Shared();
            ticket = ++shared.Requested;
        }

        await _turn.WaitAsync();
        try
        {
            if (shared.ServedUpTo >= ticket) return shared.Latest; // a read that started after this call finished

            long covers;
            lock (_gate) covers = shared.Requested; // this read starts after all of these
            var result = await read();
            shared.Latest     = result;
            shared.ServedUpTo = covers;
            return result;
        }
        finally
        {
            _turn.Release();
        }
    }
}
