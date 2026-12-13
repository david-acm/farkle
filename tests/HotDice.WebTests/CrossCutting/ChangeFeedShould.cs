using FluentAssertions;
using HotDice.WebTests.Harness.Chaos;

namespace HotDice.WebTests.CrossCutting;

/// <summary>
/// The chaos harness's wait for a broadcast (ChangeFeed) must never miss one. A broadcast applied in
/// the gap between the wait checking the count and awaiting the next change is the lost-wakeup race
/// that made chaos experiments time out with the broadcast already applied.
/// </summary>
public class ChangeFeedShould
{
  [Fact]
  public async Task WakeAWaitWhenTheBroadcastLandsBetweenItsCheckAndItsAwait()
  {
    var feed = new ChangeFeed();
    feed.BetweenCheckAndWait = () =>
    {
      feed.BetweenCheckAndWait = null; // only the first pass: the broadcast lands in the gap
      feed.Record("TableChanged");
    };
    using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(5));

    var wait = () => feed.WaitForAsync("TableChanged", 1, patience.Token);

    await wait.Should().NotThrowAsync("the broadcast was applied, so the wait completes");
  }

  [Fact]
  public async Task CompleteAtOnceWhenTheBroadcastsAreAlreadyApplied()
  {
    var feed = new ChangeFeed();
    feed.Record("TurnChanged");

    await feed.WaitForAsync("TurnChanged", 1, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
  }
}
