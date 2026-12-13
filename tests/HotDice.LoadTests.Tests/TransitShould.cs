using System.Text.Json;
using FluentAssertions;
using HotDice.Client.Realtime;
using HotDice.LoadTests.Measurement;

namespace HotDice.LoadTests.Tests;

public class TransitShould
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void ReadTheServerSendTimeFromTheCamelCasePayload() =>
        BroadcastTransit.SentAtMs(Json("""{"gameId":7,"sentAtMs":1700000000123}""")).Should().Be(1_700_000_000_123);

    [Theory]
    [InlineData("""{"gameId":7}""")]
    [InlineData("""{"sentAtMs":"soon"}""")]
    [InlineData("""[1,2]""")]
    public void HaveNoSendTimeWhenThePayloadCarriesNone(string json) =>
        BroadcastTransit.SentAtMs(Json(json)).Should().BeNull();

    [Fact]
    public void CorrectTheTransitForTheClockOffset()
    {
        // The server clock is 1 000 ms ahead: sent at 0, the answer 1 050 arrived at 100 → offset 1 000.
        var clock = new BroadcastClock();
        clock.Record(clientSentMs: 0, serverMs: 1_050, clientReceivedMs: 100);

        // Sent at server 5 000, received at client 4 120 = server 5 120.
        BroadcastTransit.Measure(clock, Json("""{"sentAtMs":5000}"""), receivedMs: 4_120).Should().Be(120);
    }

    [Fact]
    public void HaveNoTransitBeforeTheClockIsSynced() =>
        BroadcastTransit.Measure(new BroadcastClock(), Json("""{"sentAtMs":5000}"""), 6_000).Should().BeNull();

    [Fact]
    public void SummarizeP50AndP95PerMessageType()
    {
        var recorder = new TransitRecorder();
        for (var i = 1; i <= 20; i++) recorder.Record("TableChanged", i * 10);
        recorder.Record("TurnChanged", 300);
        recorder.Record("TurnChanged", null);

        recorder.Summarize().Should().Equal(
            new TransitSummary("TableChanged", Received: 20, Measured: 20, P50: 100, P95: 190, Max: 200),
            new TransitSummary("TurnChanged", Received: 2, Measured: 1, P50: 300, P95: 300, Max: 300));
    }

    [Fact]
    public void CountAnUnmeasuredTypeWithNoPercentiles()
    {
        var recorder = new TransitRecorder();
        recorder.Record("GameBegan", null);

        recorder.Summarize().Should().Equal(new TransitSummary("GameBegan", 1, 0, null, null, null));
    }

    [Fact]
    public async Task RecordFromManyPlayersAtOnce()
    {
        var recorder = new TransitRecorder();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 1_000; i++) recorder.Record("DiceRolled", i);
        })));

        recorder.Summarize().Single().Measured.Should().Be(8_000);
    }
}
