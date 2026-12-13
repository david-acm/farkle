using FluentAssertions;
using HotDice.LoadTests.Measurement;

namespace HotDice.LoadTests.Tests;

public class PercentilesShould
{
    [Fact]
    public void ReturnNullForNoValues() => Percentiles.Of([], 95).Should().BeNull();

    [Fact]
    public void ReturnTheOnlyValue() => Percentiles.Of([42], 50).Should().Be(42);

    [Theory]
    [InlineData(50, 50)]
    [InlineData(95, 95)]
    [InlineData(99, 99)]
    [InlineData(100, 100)]
    [InlineData(0.5, 1)]
    public void UseTheNearestRankOverUnsortedValues(double p, long expected)
    {
        var values = Enumerable.Range(1, 100).Select(i => (long)i).Reverse().ToArray();

        Percentiles.Of(values, p).Should().Be(expected);
    }

    [Fact]
    public void RoundTheRankUp() => Percentiles.Of([10, 20, 30, 40], 60).Should().Be(30);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100.1)]
    public void RejectAPercentileOutOfRange(double p) =>
        FluentActions.Invoking(() => Percentiles.Of([1], p)).Should().Throw<ArgumentOutOfRangeException>();
}
