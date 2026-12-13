using System.Globalization;
using HotDice.LoadTests.Planning;

namespace HotDice.LoadTests.Measurement;

/// <summary>One NBomber step's results, flattened. Latencies in ms.</summary>
public sealed record StepRow(
    string Scenario, string Step, long Ok, long Fail, long Fail5xx, double P50, double P95, double P99, double Rps);

/// <summary>A proposed SLO (docs/load-testing.md) against what a run observed; Pass is null with no data.</summary>
public sealed record SloCheck(string Name, string Threshold, string Observed, bool? Pass);

/// <summary>
/// Evaluates the PROPOSED thresholds of #423. They are not agreed yet, so the result is reported,
/// never used to fail a run.
/// </summary>
public static class SloEvaluator
{
    private const string NoData = "no data";

    public static IReadOnlyList<SloCheck> Evaluate(IReadOnlyList<StepRow> steps, IReadOnlyList<TransitSummary> transit)
    {
        var commands = steps.Where(s => Steps.Commands.Contains(s.Step) && s.Ok > 0).ToArray();
        var reads    = steps.Where(s => s.Step == Steps.GetGame && s.Ok > 0).ToArray();
        var measured = transit.Where(t => t.P95 is not null).ToArray();

        return
        [
            Worst("Command p95", 300, commands.Select(s => (s.Step, s.P95))),
            Worst("Command p99", 800, commands.Select(s => (s.Step, s.P99))),
            Worst("GET game p95", 150, reads.Select(s => (s.Step, s.P95))),
            Worst("Broadcast transit p95", 500, measured.Select(t => (t.MessageType, (double)t.P95!.Value))),
            ErrorRate(steps),
        ];
    }

    private static SloCheck Worst(string name, double limitMs, IEnumerable<(string Label, double Ms)> values)
    {
        var threshold = $"< {limitMs.ToString(CultureInfo.InvariantCulture)} ms";
        var worst     = values.OrderByDescending(v => v.Ms).FirstOrDefault();
        if (worst.Label is null) return new SloCheck(name, threshold, NoData, null);

        var rounded = Math.Round(worst.Ms, MidpointRounding.AwayFromZero);
        return new SloCheck(name, threshold,
            $"{rounded.ToString(CultureInfo.InvariantCulture)} ms ({worst.Label})", worst.Ms < limitMs);
    }

    private static SloCheck ErrorRate(IReadOnlyList<StepRow> steps)
    {
        const string name = "5xx error rate", threshold = "< 0.1 %";
        var total = steps.Sum(s => s.Ok + s.Fail);
        if (total == 0) return new SloCheck(name, threshold, NoData, null);

        var percent = 100.0 * steps.Sum(s => s.Fail5xx) / total;
        return new SloCheck(name, threshold, $"{percent.ToString("0.###", CultureInfo.InvariantCulture)} %", percent < 0.1);
    }
}
