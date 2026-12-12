namespace HotDice.DeviceTests;

/// <summary>
/// Picks which tray slots to tap so the happy path can Keep a scoring selection. Die faces are not
/// in the DOM (a 3-D CSS cube), so the test reads the roll (<c>TableCenter</c>, tray order) from the
/// backend and chooses here: a single 1, else a single 5, else the first three of a kind. Anything
/// else returns empty — the roll has no simple scoring die, and the caller records that Keep could
/// not be exercised. The local gate backend scripts every roll to six 1s, so there this is slot 0;
/// a deployed backend (#345) rolls for real.
/// </summary>
internal static class ScoringPick
{
    public static IReadOnlyList<int> Choose(IReadOnlyList<int> faces)
    {
        foreach (var single in new[] { 1, 5 })
        {
            for (var i = 0; i < faces.Count; i++)
                if (faces[i] == single) return [i];
        }

        var triple = faces
            .Select((face, index) => (face, index))
            .GroupBy(d => d.face)
            .Where(g => g.Count() >= 3)
            .OrderBy(g => g.First().index)
            .FirstOrDefault();

        return triple is null ? [] : triple.Take(3).Select(d => d.index).ToArray();
    }
}
