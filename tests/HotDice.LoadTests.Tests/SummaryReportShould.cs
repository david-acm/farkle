using FluentAssertions;
using HotDice.LoadTests.Measurement;
using HotDice.LoadTests.Planning;

namespace HotDice.LoadTests.Tests;

public class SummaryReportShould
{
    private static RunHeader Header(string scenario = "s1")
    {
        var options = LoadOptionsParser.Parse(
            ["--target", "http://localhost:5000", "--scenario", scenario, "--games", "3", "--duration", "2m", "--run-id", "r1"],
            _ => null, DateTimeOffset.UnixEpoch).Options!;
        return new RunHeader("r1", options.Scenario, "http://localhost:5000/", options);
    }

    private static readonly StepRow[] Steps =
        [new("games", "roll", 90, 10, 2, 12.34, 45.6, 80, 1.5)];

    private static readonly TransitSummary[] Transit = [new("TableChanged", 40, 38, 11, 25, 60)];

    private static readonly SloCheck[] Slos =
    [
        new("Command p95", "< 300 ms", "46 ms (roll)", true),
        new("Broadcast transit p95", "< 500 ms", "650 ms (TurnChanged)", false),
        new("GET game p95", "< 150 ms", "no data", null),
    ];

    [Fact]
    public void NameTheRunAndSayTheSlosAreProposed()
    {
        var md = SummaryReport.Markdown(Header(), Steps, Transit, Slos, null);

        md.Should().StartWith("## Load test S1 · run r1");
        md.Should().Contain("Target `http://localhost:5000/` · 2m · 3 games × 2–4 players · think 1–3 s");
        md.Should().Contain("PROPOSED");
    }

    [Fact]
    public void ListEachSloWithItsVerdict()
    {
        var md = SummaryReport.Markdown(Header(), Steps, Transit, Slos, null);

        md.Should().Contain("| Command p95 | < 300 ms | 46 ms (roll) | ✅ pass |");
        md.Should().Contain("| Broadcast transit p95 | < 500 ms | 650 ms (TurnChanged) | ❌ over |");
        md.Should().Contain("| GET game p95 | < 150 ms | no data | — |");
    }

    [Fact]
    public void TabulateStepsAndTransit()
    {
        var md = SummaryReport.Markdown(Header(), Steps, Transit, Slos, null);

        md.Should().Contain("| games | roll | 90 | 10 | 2 | 12 | 46 | 80 | 1.5 |");
        md.Should().Contain("| TableChanged | 40 | 38 | 11 | 25 | 60 |");
    }

    [Fact]
    public void SaySoWhenNoBroadcastWasReceived()
    {
        var md = SummaryReport.Markdown(Header(), Steps, [], Slos, null);

        md.Should().Contain("No broadcasts received.");
    }

    [Fact]
    public void ReportTheHotStreamOnlyWhenThereIsOne()
    {
        SummaryReport.Markdown(Header(), Steps, Transit, Slos, null).Should().NotContain("Hot stream");

        var hot = new HotStreamResult(
            [new HotGameReport(4321, new ConsistencyReport(120, [7], 130, 131, false))],
            new Dictionary<string, int> { ["200"] = 120, ["400 RolledTwice"] = 30, ["500"] = 2 });
        var md = SummaryReport.Markdown(Header("s5"), Steps, Transit, Slos, hot);

        md.Should().Contain("### Hot stream (S5)");
        md.Should().Contain("Game 4321: ❌ inconsistent: 120 accepted, highest accepted version 130, read back 131, repeated versions 7");
        md.Should().Contain("| 400 RolledTwice | 30 |");
        md.Should().Contain("| 500 | 2 |");
    }

    [Fact]
    public void ConfirmAConsistentHotStream()
    {
        var hot = new HotStreamResult(
            [new HotGameReport(1, new ConsistencyReport(5, [], 9, 9, true)), new HotGameReport(2, new ConsistencyReport(3, [], 4, 4, true))],
            new Dictionary<string, int>());

        var md = SummaryReport.Markdown(Header("s5"), Steps, Transit, Slos, hot);

        md.Should().Contain("- Game 1: ✅ consistent: 5 accepted, highest accepted version 9, read back 9");
        md.Should().Contain("- Game 2: ✅ consistent: 3 accepted, highest accepted version 4, read back 4");
    }
}
