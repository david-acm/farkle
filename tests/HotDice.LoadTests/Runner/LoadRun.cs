using System.Collections.Concurrent;
using HotDice.ApiClient;
using HotDice.LoadTests.Measurement;
using HotDice.LoadTests.Planning;
using NBomber.Contracts;

namespace HotDice.LoadTests.Runner;

/// <summary>What every scenario of one run shares: the options, the API client and the recorders.</summary>
internal sealed class LoadRun(LoadOptions options, HotDiceApiClient api, TimeProvider time)
{
    private readonly ConcurrentQueue<int> _games = new();

    public LoadOptions      Options { get; } = options;
    public HotDiceApiClient Api     { get; } = api;
    public TimeProvider     Time    { get; } = time;
    public TransitRecorder  Transit { get; } = new();

    /// <summary>Every game id this run created, so its data can be removed afterwards (cleanup.sql).</summary>
    public IReadOnlyCollection<int> CreatedGames => _games;

    public void Created(int gameId) => _games.Enqueue(gameId);

    /// <summary>A human pause between two actions; none when --think is 0.</summary>
    public Task Think(IScenarioContext ctx)
    {
        var (min, max) = (Options.Think.Min, Options.Think.Max);
        if (max <= TimeSpan.Zero) return Task.CompletedTask;

        var pause = min + ((max - min) * ctx.Random.NextDouble());
        return Task.Delay(pause, Time, ctx.ScenarioCancellationToken);
    }
}
