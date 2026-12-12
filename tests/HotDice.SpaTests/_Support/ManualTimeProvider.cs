namespace HotDice.SpaTests;

// A hand-cranked clock for the injected TimeProvider seam: time only moves when a test says so,
// so anything timed (the rage-click window, #277) is deterministic — no wall clock, no sleeping.
public sealed class ManualTimeProvider : TimeProvider
{
  private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

  public override DateTimeOffset GetUtcNow() => _now;

  public void Advance(TimeSpan by) => _now += by;

  public void AdvanceMs(int milliseconds) => Advance(TimeSpan.FromMilliseconds(milliseconds));
}
