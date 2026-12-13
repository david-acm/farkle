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
    public static IReadOnlyList<SloCheck> Evaluate(IReadOnlyList<StepRow> steps, IReadOnlyList<TransitSummary> transit) =>
        throw new NotImplementedException();
}
