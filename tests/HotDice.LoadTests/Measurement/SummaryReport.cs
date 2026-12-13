using System.Globalization;
using System.Text;
using HotDice.LoadTests.Planning;

namespace HotDice.LoadTests.Measurement;

/// <summary>What a run was, for the report header.</summary>
public sealed record RunHeader(string RunId, LoadScenario Scenario, string Target, LoadOptions Options);

/// <summary>One hot game's consistency check (a hot game that finishes is replaced, so S5 can have several).</summary>
public sealed record HotGameReport(int GameId, ConsistencyReport Consistency);

/// <summary>The S5 hot-stream results: each hot game's consistency check plus each command outcome counted.</summary>
public sealed record HotStreamResult(IReadOnlyList<HotGameReport> Games, IReadOnlyDictionary<string, int> Outcomes);

/// <summary>Renders a run as Markdown: the file the workflow appends to $GITHUB_STEP_SUMMARY.</summary>
public static class SummaryReport
{
    public static string Markdown(
        RunHeader header, IReadOnlyList<StepRow> steps, IReadOnlyList<TransitSummary> transit,
        IReadOnlyList<SloCheck> slos, HotStreamResult? hotStream)
    {
        var o  = header.Options;
        var md = new StringBuilder();

        md.AppendLine($"## Load test {header.Scenario} · run {header.RunId}");
        md.AppendLine();
        md.AppendLine($"Target `{header.Target}` · {Duration(o.Duration)} · {o.Games} games × " +
                      $"{o.Players.Min}–{o.Players.Max} players · think {Seconds(o.Think.Min)}–{Seconds(o.Think.Max)} s");
        md.AppendLine();
        md.AppendLine("> The thresholds are PROPOSED (#423, docs/load-testing.md): reported here, never a gate. " +
                      "Numbers from a local run are not capacity numbers.");
        md.AppendLine();

        md.AppendLine("### Proposed SLOs");
        md.AppendLine();
        md.AppendLine("| Check | Threshold | Observed | Result |");
        md.AppendLine("|---|---|---|---|");
        foreach (var s in slos)
            md.AppendLine($"| {s.Name} | {s.Threshold} | {s.Observed} | {Verdict(s.Pass)} |");
        md.AppendLine();

        md.AppendLine("### Steps");
        md.AppendLine();
        md.AppendLine("| Scenario | Step | OK | Failed | 5xx | p50 ms | p95 ms | p99 ms | RPS |");
        md.AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var s in steps)
            md.AppendLine($"| {s.Scenario} | {s.Step} | {s.Ok} | {s.Fail} | {s.Fail5xx} | {Ms(s.P50)} | {Ms(s.P95)} | {Ms(s.P99)} | {Num(s.Rps)} |");
        md.AppendLine();

        md.AppendLine("### Broadcast transit (client-side, skew-corrected)");
        md.AppendLine();
        if (transit.Count == 0)
        {
            md.AppendLine("No broadcasts received.");
        }
        else
        {
            md.AppendLine("| Message | Received | Measured | p50 ms | p95 ms | max ms |");
            md.AppendLine("|---|---:|---:|---:|---:|---:|");
            foreach (var t in transit)
                md.AppendLine($"| {t.MessageType} | {t.Received} | {t.Measured} | {Opt(t.P50)} | {Opt(t.P95)} | {Opt(t.Max)} |");
        }

        if (hotStream is not null)
        {
            md.AppendLine();
            md.AppendLine("### Hot stream (S5)");
            md.AppendLine();
            foreach (var game in hotStream.Games)
            {
                var c      = game.Consistency;
                var detail = $"{c.Successes} accepted, highest accepted version {c.MaxSeen}, read back {c.Final}";
                if (c.DuplicateVersions.Count > 0)
                    detail += $", repeated versions {string.Join(", ", c.DuplicateVersions)}";
                md.AppendLine($"- Game {game.GameId}: {(c.Consistent ? "✅ consistent" : "❌ inconsistent")}: {detail}");
            }

            md.AppendLine();
            md.AppendLine("| Outcome | Count |");
            md.AppendLine("|---|---:|");
            foreach (var (outcome, count) in hotStream.Outcomes.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                md.AppendLine($"| {outcome} | {count} |");
        }

        return md.ToString();
    }

    private static string Verdict(bool? pass) => pass switch { true => "✅ pass", false => "❌ over", null => "—" };

    private static string Ms(double ms) => Math.Round(ms, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture);

    private static string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Opt(long? v) => v?.ToString(CultureInfo.InvariantCulture) ?? "—";

    private static string Seconds(TimeSpan t) => t.TotalSeconds.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Duration(TimeSpan t) =>
        t.TotalHours >= 1 && t.TotalHours % 1 == 0 ? $"{t.TotalHours}h"
        : t.TotalMinutes >= 1 && t.TotalMinutes % 1 == 0 ? $"{t.TotalMinutes}m"
        : $"{Num(t.TotalSeconds)}s";
}
