using FluentAssertions;
using HotDice.Client.Realtime;
using Xunit;

namespace HotDice.Client.Tests.Realtime;

// #242 — broadcast→receive latency across two clocks. The server stamps its send time; the client
// receives on its own clock, which can be off by any amount, so the naive difference is meaningless.
// BroadcastClock estimates the offset NTP-style from a ServerTime round trip and keeps the sample
// with the smallest round trip (the tightest bound: the true offset is within ±RTT/2 of it).
public class BroadcastClockShould
{
  [Fact]
  public void ReportNoTransit_BeforeAnySync()
  {
    var clock = new BroadcastClock();

    clock.TransitMs(serverSentMs: 1_000, clientReceivedMs: 1_050).Should().BeNull();
    clock.IsSynced.Should().BeFalse();
  }

  [Fact]
  public void CorrectTheTransitForAClientClockThatRunsAhead()
  {
    // The client clock is 5 000 ms ahead: it sends at 10 000 (server 5 000 + 0), the server stamps
    // 5 010 at the midpoint of a 20 ms round trip, the reply lands at client 10 020.
    var clock = new BroadcastClock();
    clock.Record(clientSentMs: 10_000, serverMs: 5_010, clientReceivedMs: 10_020);

    clock.OffsetMs.Should().Be(-5_000);
    clock.RoundTripMs.Should().Be(20);
    // Server sent at 6 000; the client saw it at its 11 040 (server 6 040): 40 ms in transit.
    clock.TransitMs(serverSentMs: 6_000, clientReceivedMs: 11_040).Should().Be(40);
  }

  [Fact]
  public void KeepTheSampleWithTheSmallestRoundTrip()
  {
    var clock = new BroadcastClock();
    clock.Record(clientSentMs: 0, serverMs: 1_100, clientReceivedMs: 200);   // RTT 200, offset 1 000
    clock.Record(clientSentMs: 1_000, serverMs: 1_990, clientReceivedMs: 1_020); // RTT 20, offset 980
    clock.Record(clientSentMs: 2_000, serverMs: 3_500, clientReceivedMs: 2_300); // RTT 300 — ignored

    clock.OffsetMs.Should().Be(980);
    clock.RoundTripMs.Should().Be(20);
  }

  [Fact]
  public void NeverReportANegativeTransit()
  {
    // Within the ±RTT/2 uncertainty a fast broadcast can compute slightly negative; clamp to 0.
    var clock = new BroadcastClock();
    clock.Record(clientSentMs: 0, serverMs: 10, clientReceivedMs: 20);

    clock.TransitMs(serverSentMs: 100, clientReceivedMs: 95).Should().Be(0);
  }

  [Fact]
  public void DescribeABroadcastSampleWithItsUncertainty()
  {
    var clock = new BroadcastClock();
    clock.Record(clientSentMs: 0, serverMs: 10, clientReceivedMs: 20);

    var props = clock.Describe("TurnChanged", causedByOperationId: "abc", serverSentMs: 100, clientReceivedMs: 130);

    props.Should().BeEquivalentTo(new Dictionary<string, string?>
    {
      ["messageType"] = "TurnChanged",
      ["causedByOperationId"] = "abc",
      ["transitMs"] = "30",
      ["clockOffsetMs"] = "0",
      ["clockRttMs"] = "20",
    });
  }

  [Fact]
  public void DescribeAnUnmeasurableSampleWithoutATransit()
  {
    // Not synced, or an older server that sent no timestamp: still counted, transit left empty.
    var props = new BroadcastClock().Describe("TableChanged", null, serverSentMs: null, clientReceivedMs: 130);

    props["messageType"].Should().Be("TableChanged");
    props["transitMs"].Should().BeNull();
    props["clockRttMs"].Should().BeNull();
  }

  [Fact]
  public async Task SyncFromSeveralRoundTripsKeepingTheTightest()
  {
    var clock = new BroadcastClock();
    var now = 0L;
    var replies = new Queue<(long Server, long Rtt)>([(1_100, 200), (1_250, 20), (1_600, 300)]);

    // Each ask advances the client clock by that sample's round trip: sent at 0, 200, 220.
    await clock.SyncAsync(() =>
    {
      var (server, rtt) = replies.Dequeue();
      now += rtt;
      return Task.FromResult(server);
    }, () => now, samples: 3);

    clock.RoundTripMs.Should().Be(20);
    clock.OffsetMs.Should().Be(1_250 - ((200 + 220) / 2)); // the second sample: sent 200, back at 220
  }

  [Theory]
  [MemberData(nameof(SyncFailures))]
  public async Task LeaveTheClockAsItWas_WhenTheSyncFails(Exception failure)
  {
    // An older server with no ServerTime, or the connection dropping mid-sync, must never fail the
    // connect the sync runs inside.
    var clock = new BroadcastClock();

    await clock.SyncAsync(() => Task.FromException<long>(failure), () => 0, samples: 3);

    clock.IsSynced.Should().BeFalse();
  }

  public static TheoryData<Exception> SyncFailures() => new()
  {
    new Microsoft.AspNetCore.SignalR.HubException("no such method"),
    new InvalidOperationException("not connected"),
    new IOException("connection reset"),
  };
}
