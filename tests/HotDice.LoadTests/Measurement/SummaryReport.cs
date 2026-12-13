using HotDice.LoadTests.Planning;

namespace HotDice.LoadTests.Measurement;

/// <summary>What a run was, for the report header.</summary>
public sealed record RunHeader(string RunId, LoadScenario Scenario, string Target, LoadOptions Options);

/// <summary>The S5 hot-stream results: the consistency check plus each command outcome counted.</summary>
public sealed record HotStreamResult(ConsistencyReport Consistency, IReadOnlyDictionary<string, int> Outcomes);

/// <summary>Renders a run as Markdown: the file the workflow appends to $GITHUB_STEP_SUMMARY.</summary>
public static class SummaryReport
{
    public static string Markdown(
        RunHeader header, IReadOnlyList<StepRow> steps, IReadOnlyList<TransitSummary> transit,
        IReadOnlyList<SloCheck> slos, HotStreamResult? hotStream) => throw new NotImplementedException();
}
