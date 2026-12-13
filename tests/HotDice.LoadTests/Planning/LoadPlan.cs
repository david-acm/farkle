namespace HotDice.LoadTests.Planning;

public enum PhaseKind
{
    Ramp,
    Hold,
}

/// <summary>
/// One stretch of a load shape: <see cref="PhaseKind.Ramp"/> moves linearly to <paramref name="Copies"/>
/// over <paramref name="During"/>; <see cref="PhaseKind.Hold"/> keeps that many running.
/// </summary>
public sealed record LoadPhase(PhaseKind Kind, int Copies, TimeSpan During);

/// <summary>
/// The shape of each NBomber scenario a run registers. A copy of <see cref="Games"/> plays whole
/// games back to back; a copy of <see cref="HotWriters"/> hammers the one hot game (S5); a copy of
/// <see cref="HistoryReaders"/> pages the game history (S6). An empty list means "not in this run".
/// </summary>
public sealed record ScenarioPlan(
    IReadOnlyList<LoadPhase> Games,
    IReadOnlyList<LoadPhase> HotWriters,
    IReadOnlyList<LoadPhase> HistoryReaders);

/// <summary>The load shapes of the #423 scenario table.</summary>
public static class LoadPlan
{
    private static readonly TimeSpan Minute     = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SpikeRamp  = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Recovery   = TimeSpan.FromMinutes(2);

    public static ScenarioPlan For(LoadOptions o) => o.Scenario switch
    {
        // Steady: N games for the duration.
        LoadScenario.S1 or LoadScenario.S4 => Only([Hold(o.Games, o.Duration)]),

        // Ramp to break: add ramp-step games every minute up to max-games, then hold for the duration.
        // The capacity is read off the per-minute timeline of the report (docs/load-testing.md).
        LoadScenario.S2 => Only([.. RampSteps(o.RampStep, o.MaxGames), Hold(o.MaxGames, o.Duration)]),

        // Spike: from idle to factor × games within 30 s, hold, drop back to the S1 load and watch it recover.
        LoadScenario.S3 => Only(
        [
            new LoadPhase(PhaseKind.Ramp, o.Games * o.SpikeFactor, SpikeRamp),
            Hold(o.Games * o.SpikeFactor, o.Duration),
            new LoadPhase(PhaseKind.Ramp, o.Games, SpikeRamp),
            Hold(o.Games, Recovery),
        ]),

        LoadScenario.S5 => new ScenarioPlan([], [Hold(o.Writers, o.Duration)], []),

        // Read mix: S1 plus history readers alongside.
        _ => new ScenarioPlan([Hold(o.Games, o.Duration)], [], [Hold(o.Readers, o.Duration)]),
    };

    private static ScenarioPlan Only(IReadOnlyList<LoadPhase> games) => new(games, [], []);

    private static LoadPhase Hold(int copies, TimeSpan during) => new(PhaseKind.Hold, copies, during);

    private static IEnumerable<LoadPhase> RampSteps(int step, int max)
    {
        for (var games = step; ; games += step)
        {
            yield return Hold(Math.Min(games, max), Minute);
            if (games >= max) yield break;
        }
    }
}
