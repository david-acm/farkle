using HotDice.Client.Realtime;

namespace HotDice.Client.Tests.Realtime;

/// <summary>
/// #422 — several triggers can ask for a fresh game snapshot at once: page load, the hub connect,
/// an automatic reconnect, an app resume. Their reads must not overlap (whichever finished last used
/// to win, even if it started first), yet every trigger must still get a read that started after it
/// asked — a read already in flight may predate the very gap the trigger is there to heal.
/// </summary>
public class SerialSnapshotReadsShould
{
    private readonly SerialSnapshotReads<int, int> reads = new();
    private const int Game = 42;
    private readonly List<TaskCompletionSource<int>> started = [];
    private int inFlight;
    private int maxInFlight;

    private Task<int> Read()
    {
        maxInFlight = Math.Max(maxInFlight, ++inFlight);
        var read = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        started.Add(read);
        return Finish(read.Task);
    }

    private async Task<int> Finish(Task<int> read)
    {
        try { return await read; }
        finally { inFlight--; }
    }

    [Fact]
    public async Task ReadOnce_WhenNothingIsInFlight()
    {
        var result = reads.ReadAsync(Game, Read);
        started.Should().ContainSingle();
        started[0].SetResult(7);

        (await result).Should().Be(7);
    }

    [Fact]
    public async Task WaitForTheReadInFlight_BeforeStartingTheNext()
    {
        var first  = reads.ReadAsync(Game, Read);
        var second = reads.ReadAsync(Game, Read);
        started.Should().ContainSingle("the second trigger waits for the read in flight");

        started[0].SetResult(1);
        (await first).Should().Be(1);
        await WaitUntil(() => started.Count == 2);
        started[1].SetResult(2);

        (await second).Should().Be(2, "it gets a read that started after it asked, not the older one");
        maxInFlight.Should().Be(1);
    }

    [Fact]
    public async Task ShareOneFollowUpRead_AmongTheTriggersThatArriveDuringARead()
    {
        var first = reads.ReadAsync(Game, Read);
        var joiners = Enumerable.Range(0, 3).Select(_ => reads.ReadAsync(Game, Read)).ToList();

        started[0].SetResult(1);
        await first;
        await WaitUntil(() => started.Count == 2);
        started[1].SetResult(2);

        (await Task.WhenAll(joiners)).Should().OnlyContain(r => r == 2);
        started.Should().HaveCount(2, "the three triggers share one follow-up read");
    }

    // A read is shared only by triggers for the same game: a trigger for another game (the player
    // navigated away while a read was in flight) waits its turn but gets its own read.
    [Fact]
    public async Task NotShareARead_BetweenDifferentGames()
    {
        var gameA = reads.ReadAsync(1, Read);
        var gameB = reads.ReadAsync(2, Read);

        started[0].SetResult(1);
        (await gameA).Should().Be(1);
        await WaitUntil(() => started.Count == 2);
        started[1].SetResult(2);

        (await gameB).Should().Be(2, "game B must never be handed game A's snapshot");
        maxInFlight.Should().Be(1);
    }

    [Fact]
    public async Task ShareAFollowUpRead_OnlyAmongTriggersForTheSameGame()
    {
        var first = reads.ReadAsync(1, Read);
        var gameA = reads.ReadAsync(1, Read);
        var gameB = reads.ReadAsync(2, Read);

        started[0].SetResult(10);
        await first;
        await WaitUntil(() => started.Count == 2);
        started[1].SetResult(11);
        await WaitUntil(() => started.Count == 3);
        started[2].SetResult(20);

        (await gameA).Should().Be(11);
        (await gameB).Should().Be(20);
        maxInFlight.Should().Be(1);
    }

    [Fact]
    public async Task LetTheNextTriggerRead_AfterAReadFailed()
    {
        var failing = reads.ReadAsync(Game, Read);
        started[0].SetException(new HttpRequestException("offline"));
        await failing.Invoking(async t => await t).Should().ThrowAsync<HttpRequestException>();

        var next = reads.ReadAsync(Game, Read);
        await WaitUntil(() => started.Count == 2);
        started[1].SetResult(3);

        (await next).Should().Be(3);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        // Continuations run on the thread pool: poll (bounded) rather than assume a few yields suffice.
        for (var i = 0; i < 2_000 && !condition(); i++)
            await Task.Delay(1);
        condition().Should().BeTrue();
    }
}
