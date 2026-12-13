using FluentAssertions;
using HotDice.LoadTests.Planning;

namespace HotDice.LoadTests.Tests;

public class LoadPlanShould
{
    private static LoadOptions Options(string scenario, params string[] extra) =>
        LoadOptionsParser.Parse(
            ["--target", "http://localhost:5000", "--scenario", scenario, .. extra],
            _ => null, DateTimeOffset.UnixEpoch).Options!;

    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    [Fact]
    public void HoldTheGamesSteadyForS1()
    {
        var plan = LoadPlan.For(Options("s1", "--games", "10", "--duration", "15m"));

        plan.Games.Should().Equal(new LoadPhase(PhaseKind.Hold, 10, TimeSpan.FromMinutes(15)));
        plan.HotWriters.Should().BeEmpty();
        plan.HistoryReaders.Should().BeEmpty();
    }

    [Fact]
    public void AddGamesEveryMinuteThenHoldForS2()
    {
        var plan = LoadPlan.For(Options("s2", "--ramp-step", "5", "--max-games", "12", "--duration", "2m"));

        plan.Games.Should().Equal(
            new LoadPhase(PhaseKind.Hold, 5, Minute),
            new LoadPhase(PhaseKind.Hold, 10, Minute),
            new LoadPhase(PhaseKind.Hold, 12, Minute),
            new LoadPhase(PhaseKind.Hold, 12, TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public void SpikeFromIdleWithinThirtySecondsThenRecoverForS3()
    {
        var plan = LoadPlan.For(Options("s3", "--games", "4", "--spike-factor", "10", "--duration", "3m"));

        var half = TimeSpan.FromSeconds(30);
        plan.Games.Should().Equal(
            new LoadPhase(PhaseKind.Ramp, 40, half),
            new LoadPhase(PhaseKind.Hold, 40, TimeSpan.FromMinutes(3)),
            new LoadPhase(PhaseKind.Ramp, 4, half),
            new LoadPhase(PhaseKind.Hold, 4, TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public void HoldForTheWholeSoakForS4()
    {
        var plan = LoadPlan.For(Options("s4", "--games", "20"));

        plan.Games.Should().Equal(new LoadPhase(PhaseKind.Hold, 20, TimeSpan.FromHours(2)));
    }

    [Fact]
    public void RunOnlyTheHotWritersForS5()
    {
        var plan = LoadPlan.For(Options("s5", "--writers", "25", "--duration", "1m"));

        plan.Games.Should().BeEmpty();
        plan.HotWriters.Should().Equal(new LoadPhase(PhaseKind.Hold, 25, Minute));
        plan.HistoryReaders.Should().BeEmpty();
    }

    [Fact]
    public void AddHistoryReadersToS1ForS6()
    {
        var plan = LoadPlan.For(Options("s6", "--games", "6", "--readers", "3", "--duration", "5m"));

        plan.Games.Should().Equal(new LoadPhase(PhaseKind.Hold, 6, TimeSpan.FromMinutes(5)));
        plan.HistoryReaders.Should().Equal(new LoadPhase(PhaseKind.Hold, 3, TimeSpan.FromMinutes(5)));
    }
}
