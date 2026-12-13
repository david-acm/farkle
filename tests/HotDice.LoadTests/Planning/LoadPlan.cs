namespace HotDice.LoadTests.Planning;

public enum PhaseKind { Ramp, Hold }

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

public static class LoadPlan
{
    public static ScenarioPlan For(LoadOptions options) => throw new NotImplementedException();
}
