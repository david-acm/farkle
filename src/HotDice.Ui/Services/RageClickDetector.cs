namespace HotDice.Ui.Services;

/// <summary>
/// #277 — decides when a run of clicks is a "rage burst": at least <c>threshold</c> clicks inside a
/// sliding <c>window</c>, all landing in roughly the same spot (within <c>spreadPx</c> on both
/// axes). Normal play is quick too, but it lands on <i>different</i> controls (roll, a die, keep,
/// pass), so scattered clicks never count.
///
/// A burst is reported <b>once per flurry</b>: after reporting, the detector stays silent until a
/// whole window passes with no click at all, however long the user keeps hammering.
///
/// Pure and clock-injected (<see cref="TimeProvider"/>) so the rule is tested without a browser or
/// a wall clock; it replaces the old <c>window.farkleRageClick</c> script, which only existed in the
/// web host's page and so never ran inside the mobile app's WebView.
/// </summary>
public sealed class RageClickDetector(
  TimeProvider time, int threshold = RageClickDetector.DefaultThreshold, TimeSpan? window = null,
  double spreadPx = RageClickDetector.DefaultSpreadPx)
{
  public const int    DefaultThreshold = 4;
  public const int    DefaultWindowMs  = 1000;
  public const double DefaultSpreadPx  = 80;

  private readonly TimeSpan _window = window ?? TimeSpan.FromMilliseconds(DefaultWindowMs);
  private readonly Queue<(DateTimeOffset At, double X, double Y)> _clicks = new();

  private DateTimeOffset? _lastClick;
  private bool            _reported;

  /// <summary>
  /// Records a click at viewport position (<paramref name="x"/>, <paramref name="y"/>). Returns
  /// the number of clicks in the burst when this click completes one, otherwise <c>null</c>.
  /// </summary>
  public int? RegisterClick(double x, double y)
  {
    var now = time.GetUtcNow();

    // A whole window of silence ends the current flurry: forget it and start counting afresh.
    if (_lastClick is { } last && now - last > _window)
    {
      _clicks.Clear();
      _reported = false;
    }

    _lastClick = now;

    if (_reported) return null; // same flurry, already reported

    _clicks.Enqueue((now, x, y));
    // Judge only the most recent `threshold` clicks: a normal click somewhere else a moment
    // before the hammering starts (say, Keep, then a dead Pass Turn) must not mask the burst.
    while (_clicks.Count > threshold || now - _clicks.Peek().At > _window) _clicks.Dequeue();

    if (_clicks.Count < threshold) return null;

    var spread = Math.Max(_clicks.Max(c => c.X) - _clicks.Min(c => c.X),
                          _clicks.Max(c => c.Y) - _clicks.Min(c => c.Y));
    if (spread > spreadPx) return null; // quick, but all over the page — not rage

    var count = _clicks.Count;
    _clicks.Clear();
    _reported = true;
    return count;
  }
}
