namespace HotDice.LoadTests.Measurement;

public sealed record ConsistencyReport(
    int Successes, IReadOnlyList<long> DuplicateVersions, long MaxSeen, long Final, bool Consistent);

/// <summary>
/// The S5 check (#423): every accepted command appends at least one event, so the stream versions
/// in the accepted responses must be distinct (a repeat means a lost or duplicated append), and the
/// version a fresh read returns afterwards must be the highest one any response reported.
/// </summary>
public static class StreamConsistency
{
    public static ConsistencyReport Check(IReadOnlyCollection<long> acceptedVersions, long finalVersion)
    {
        var duplicates = acceptedVersions
            .GroupBy(v => v).Where(g => g.Count() > 1).Select(g => g.Key).Order().ToArray();
        var maxSeen = acceptedVersions.Count == 0 ? 0 : acceptedVersions.Max();

        return new ConsistencyReport(
            acceptedVersions.Count, duplicates, maxSeen, finalVersion,
            Consistent: duplicates.Length == 0 && finalVersion == maxSeen);
    }
}
