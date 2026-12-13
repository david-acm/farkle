using System.Globalization;
using FluentAssertions;
using HotDice.WebTests.Harness;
using HotDice.WebTests.Harness.Chaos;
using Microsoft.Extensions.Time.Testing;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 F11 — clock skew between server and client. The client measures broadcast transit as
/// received + offset − sentAtMs, with the offset taken from ServerTime round trips (BroadcastClock).
/// Every clock here is frozen and moved by hand, so the transit is exact: 40 ms pass on the client and
/// 15 ms on the server between the sync and the broadcast, so a correctly corrected transit is 25 ms
/// whichever way the clocks disagree, and an uncorrected one would be an hour out.
/// </summary>
[Collection(ClockSkewCollection.Name)]
[Trait("Category", "Chaos")]
public class ClockSkewShould(ClockSkewAppFixture fixture) : IntegrationTest(fixture)
{
  [Theory]
  [InlineData(-1)] // the client's clock is behind the server's
  [InlineData(+1)] // the client's clock is ahead
  public async Task MeasureTheBroadcastTransitCorrectedForTheSkew(int clientHoursFromServer)
  {
    var serverStart = fixture.ServerClock.GetUtcNow();
    var clientClock = new FakeTimeProvider(serverStart + TimeSpan.FromHours(clientHoursFromServer));
    await using var player = await ChaosPlayer.CreateAsync(Host, "Bob", clientClock);
    var (gameId, player1, _) = await StartTwoPlayerGameAsync();
    await player.DispatchAsync(new HotDice.Ui.Features.GameState.SetGameId.Action(new(gameId)));
    await player.Lifecycle.StartSessionAsync(gameId, playerId: 2);

    clientClock.Advance(TimeSpan.FromMilliseconds(40));
    fixture.ServerClock.Advance(TimeSpan.FromMilliseconds(15));
    await TrackAsync(() => RollAsync(gameId, player1));
    await player.WaitForBroadcastAsync("DiceRolled");

    // Only the roll's: the begin's GameBegan is sent after BeginAsync returns, so it can still reach
    // the freshly connected client (it did on CI), measured with the clocks before they moved.
    var received = player.Telemetry.Named("Realtime.BroadcastReceived").Single(e => e["messageType"] == "DiceRolled");
    received["clockOffsetMs"].Should().Be((-clientHoursFromServer * 3_600_000L).ToString(CultureInfo.InvariantCulture));
    received["clockRttMs"].Should().Be("0", "frozen clocks: the sync round trip takes no client time");
    received["transitMs"].Should().Be("25");
  }
}
