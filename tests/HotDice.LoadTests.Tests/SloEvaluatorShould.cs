using FluentAssertions;
using HotDice.LoadTests.Measurement;

namespace HotDice.LoadTests.Tests;

public class SloEvaluatorShould
{
    private static StepRow Row(string step, double p95, double p99 = 0, long ok = 100, long fail = 0, long fail5xx = 0) =>
        new("games", step, ok, fail, fail5xx, P50: p95 / 2, P95: p95, P99: p99, Rps: 1);

    private static SloCheck Named(IReadOnlyList<SloCheck> checks, string name) => checks.Single(c => c.Name == name);

    [Fact]
    public void JudgeTheCommandP95ByTheSlowestCommand()
    {
        var checks = SloEvaluator.Evaluate([Row("roll", 120), Row("pass", 310), Row("get-game", 900)], []);

        var check = Named(checks, "Command p95");
        check.Pass.Should().BeFalse();
        check.Observed.Should().Be("310 ms (pass)");
        check.Threshold.Should().Be("< 300 ms");
    }

    [Fact]
    public void JudgeTheCommandP99()
    {
        var checks = SloEvaluator.Evaluate([Row("roll", 100, p99: 700), Row("keep", 100, p99: 650)], []);

        Named(checks, "Command p99").Should().Be(new SloCheck("Command p99", "< 800 ms", "700 ms (roll)", true));
    }

    [Fact]
    public void JudgeTheGetGameP95Separately()
    {
        var checks = SloEvaluator.Evaluate([Row("roll", 100), Row("get-game", 149.6)], []);

        Named(checks, "GET game p95").Should().Be(new SloCheck("GET game p95", "< 150 ms", "150 ms (get-game)", true));
    }

    [Fact]
    public void JudgeTheTransitP95ByTheSlowestMessageType()
    {
        var checks = SloEvaluator.Evaluate([], [
            new TransitSummary("TableChanged", 10, 10, 50, 200, 300),
            new TransitSummary("TurnChanged", 10, 10, 90, 650, 700),
            new TransitSummary("GameBegan", 3, 0, null, null, null),
        ]);

        Named(checks, "Broadcast transit p95")
            .Should().Be(new SloCheck("Broadcast transit p95", "< 500 ms", "650 ms (TurnChanged)", false));
    }

    [Fact]
    public void JudgeThe5xxRateAcrossEveryStep()
    {
        var checks = SloEvaluator.Evaluate(
            [Row("roll", 100, ok: 9_990, fail: 10, fail5xx: 5), Row("get-game", 50, ok: 10_000)], []);

        Named(checks, "5xx error rate").Should().Be(new SloCheck("5xx error rate", "< 0.1 %", "0.025 %", true));
    }

    [Fact]
    public void ReportNoVerdictWithoutData()
    {
        var checks = SloEvaluator.Evaluate([], []);

        checks.Select(c => c.Name).Should().Equal(
            "Command p95", "Command p99", "GET game p95", "Broadcast transit p95", "5xx error rate");
        checks.Should().OnlyContain(c => c.Pass == null && c.Observed == "no data");
    }
}
