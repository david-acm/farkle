using HotDice.Ui.Services;

namespace HotDice.SpaTests.Services;

// #277 — the rage-click rule, isolated from the DOM: a burst is >= 4 clicks inside a sliding
// 1000 ms window that all land in roughly the same spot, reported exactly once per flurry. Driven
// by a hand-cranked TimeProvider, so every timing edge here is exact rather than "fast enough".
public class RageClickDetectorShould
{
  private readonly ManualTimeProvider _time = new();
  private readonly RageClickDetector  _sut;

  public RageClickDetectorShould() => _sut = new RageClickDetector(_time);

  // Clicks the same spot `count` times, `gapMs` apart, and returns what each click reported.
  private List<int?> Click(int count, int gapMs, double x = 100, double y = 100)
  {
    var reports = new List<int?>();
    for (var i = 0; i < count; i++)
    {
      reports.Add(_sut.RegisterClick(x, y));
      _time.AdvanceMs(gapMs);
    }

    return reports;
  }

  [Fact]
  public void StaySilent_BelowTheThreshold()
  {
    Click(count: 3, gapMs: 50).Should().AllSatisfy(r => r.Should().BeNull());
  }

  [Fact]
  public void ReportTheBurst_OnTheFourthRapidClick()
  {
    Click(count: 4, gapMs: 50).Should().Equal(null, null, null, 4);
  }

  [Fact]
  public void StaySilent_WhenTheClicksAreSlowerThanTheWindow()
  {
    // 400 ms apart: by the fourth click the first is 1200 ms old and has slid out of the window.
    Click(count: 8, gapMs: 400).Should().AllSatisfy(r => r.Should().BeNull());
  }

  [Fact]
  public void CountAClickExactlyOnTheWindowEdge()
  {
    // 4 clicks spanning exactly 999 ms are still inside the 1000 ms window.
    Click(count: 4, gapMs: 333).Should().Equal(null, null, null, 4);
  }

  [Fact]
  public void StaySilent_WhenTheClicksAreScatteredAcrossThePage()
  {
    // Normal play: roll, a die, keep, pass — quick, but on different controls.
    _sut.RegisterClick(10, 10).Should().BeNull();
    _sut.RegisterClick(300, 10).Should().BeNull();
    _sut.RegisterClick(10, 400).Should().BeNull();
    _sut.RegisterClick(300, 400).Should().BeNull();
  }

  [Fact]
  public void TolerateASmallWobbleAroundTheSameSpot()
  {
    // A finger never lands on the same pixel twice.
    _sut.RegisterClick(100, 100).Should().BeNull();
    _sut.RegisterClick(120, 95).Should().BeNull();
    _sut.RegisterClick(90, 130).Should().BeNull();
    _sut.RegisterClick(110, 110).Should().Be(4);
  }

  [Fact]
  public void ReportTheBurst_EvenRightAfterANormalClickElsewhere()
  {
    // Found by the storyboard run: Keep (over there), then hammering one dead spot. The earlier
    // click is still inside the window but is not part of the burst and must not mask it.
    _sut.RegisterClick(900, 700).Should().BeNull();
    _time.AdvanceMs(100);

    Click(count: 4, gapMs: 50).Should().Equal(null, null, null, 4);
  }

  [Fact]
  public void ReportOnlyOnce_HoweverLongTheFlurryGoesOn()
  {
    // 30 clicks, 100 ms apart = a 3 s flurry spanning several windows: still one burst.
    Click(count: 30, gapMs: 100).Count(r => r is not null).Should().Be(1);
  }

  [Fact]
  public void ReportAgain_AfterAQuietGap()
  {
    Click(count: 6, gapMs: 50);
    _time.AdvanceMs(1001); // the flurry is over once a whole window passes with no click

    Click(count: 4, gapMs: 50).Should().Equal(null, null, null, 4);
  }

  [Fact]
  public void NotCarryStaleClicksIntoTheNextBurst()
  {
    Click(count: 3, gapMs: 50);
    _time.AdvanceMs(5000);

    // Only one fresh click — the three old ones must not complete a burst with it.
    _sut.RegisterClick(100, 100).Should().BeNull();
  }

  [Fact]
  public void HonourCustomThresholdAndWindow()
  {
    var sut = new RageClickDetector(_time, threshold: 2, window: TimeSpan.FromMilliseconds(200));

    sut.RegisterClick(0, 0).Should().BeNull();
    _time.AdvanceMs(150);
    sut.RegisterClick(0, 0).Should().Be(2);
  }
}
