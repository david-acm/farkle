using FluentAssertions;
using HotDice.LoadTests.Measurement;

namespace HotDice.LoadTests.Tests;

public class StreamConsistencyShould
{
    [Fact]
    public void PassWhenVersionsAreDistinctAndTheReadMatchesTheLast()
    {
        var report = StreamConsistency.Check([3, 5, 4, 8, 6], finalVersion: 8);

        report.Should().Be(new ConsistencyReport(5, [], MaxSeen: 8, Final: 8, Consistent: true))
            .And.Subject.As<ConsistencyReport>().DuplicateVersions.Should().BeEmpty();
        report.Consistent.Should().BeTrue();
    }

    [Fact]
    public void FailOnTwoAcceptedCommandsAtTheSameVersion()
    {
        var report = StreamConsistency.Check([3, 5, 5, 7, 7, 7], finalVersion: 7);

        report.Consistent.Should().BeFalse();
        report.DuplicateVersions.Should().Equal(5, 7);
    }

    [Fact]
    public void FailWhenTheReadDisagreesWithTheLastAcceptedVersion()
    {
        StreamConsistency.Check([3, 4], finalVersion: 6).Consistent.Should().BeFalse();
        StreamConsistency.Check([3, 4], finalVersion: 3).Consistent.Should().BeFalse();
    }

    [Fact]
    public void PassWithNoAcceptedCommandsWhenNothingWasRead()
    {
        var report = StreamConsistency.Check([], finalVersion: 0);

        report.Consistent.Should().BeTrue();
        report.MaxSeen.Should().Be(0);
    }
}
