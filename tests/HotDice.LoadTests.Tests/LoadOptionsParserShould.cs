using FluentAssertions;
using HotDice.LoadTests.Planning;

namespace HotDice.LoadTests.Tests;

public class LoadOptionsParserShould
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 9, 5, 7, TimeSpan.Zero);

    private static ParseResult Parse(string[] args, Dictionary<string, string>? env = null) =>
        LoadOptionsParser.Parse(args, k => env is not null && env.TryGetValue(k, out var v) ? v : null, Now);

    [Fact]
    public void ApplyTheS1DefaultsToABareTarget()
    {
        var result = Parse(["--target", "http://localhost:5000"]);

        result.IsValid.Should().BeTrue(string.Join("; ", result.Errors));
        var o = result.Options!;
        o.Target.Should().Be(new Uri("http://localhost:5000"));
        o.Scenario.Should().Be(LoadScenario.S1);
        o.Games.Should().Be(5);
        o.Players.Should().Be(new IntRange(2, 4));
        o.Duration.Should().Be(TimeSpan.FromMinutes(15));
        o.Think.Should().Be(new ThinkTime(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)));
        o.TurnsPerPlayer.Should().Be(3);
        o.WarmUp.Should().Be(TimeSpan.FromSeconds(30));
        o.AllowProduction.Should().BeFalse();
        o.ReportDir.Should().Be("load-report");
        o.RunId.Should().Be("20261213-090507");
    }

    [Fact]
    public void ReadEveryOptionInBothSpellings()
    {
        var result = Parse([
            "--target=https://dev.example.com/", "--scenario", "s5", "--games=7", "--players", "3",
            "--duration", "90s", "--think", "0.5-1", "--turns", "2", "--ramp-step", "4", "--max-games", "40",
            "--spike-factor", "8", "--writers", "30", "--readers", "6", "--allow-production", "true",
            "--production-hosts", "a.example.com, b.example.com", "--allowed-hosts", "load.example.com",
            "--report-dir", "out", "--run-id", "ci-42",
        ]);

        result.IsValid.Should().BeTrue(string.Join("; ", result.Errors));
        var o = result.Options!;
        o.Scenario.Should().Be(LoadScenario.S5);
        o.Games.Should().Be(7);
        o.Players.Should().Be(new IntRange(3, 3));
        o.Duration.Should().Be(TimeSpan.FromSeconds(90));
        o.Think.Should().Be(new ThinkTime(TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1)));
        o.TurnsPerPlayer.Should().Be(2);
        o.RampStep.Should().Be(4);
        o.MaxGames.Should().Be(40);
        o.SpikeFactor.Should().Be(8);
        o.Writers.Should().Be(30);
        o.Readers.Should().Be(6);
        o.AllowProduction.Should().BeTrue();
        o.ProductionHosts.Should().Equal("a.example.com", "b.example.com");
        o.AllowedHosts.Should().Equal("load.example.com");
        o.ReportDir.Should().Be("out");
        o.RunId.Should().Be("ci-42");
        o.PlayerName(2).Should().Be("load-ci-42-p2");
    }

    [Theory]
    [InlineData(LoadScenario.S1, 15 * 60)]
    [InlineData(LoadScenario.S2, 2 * 60)]
    [InlineData(LoadScenario.S3, 2 * 60)]
    [InlineData(LoadScenario.S4, 2 * 60 * 60)]
    [InlineData(LoadScenario.S5, 2 * 60)]
    [InlineData(LoadScenario.S6, 15 * 60)]
    public void DefaultTheDurationPerScenario(LoadScenario scenario, int seconds)
    {
        var result = Parse(["--target", "http://localhost:5000", "--scenario", scenario.ToString()]);

        result.Options!.Duration.Should().Be(TimeSpan.FromSeconds(seconds));
    }

    [Theory]
    [InlineData("500ms", 500)]
    [InlineData("45s", 45_000)]
    [InlineData("15m", 900_000)]
    [InlineData("2h", 7_200_000)]
    [InlineData("1.5m", 90_000)]
    public void ParseDurations(string text, int ms)
    {
        Parse(["--target", "http://x", "--duration", text]).Options!.Duration
            .Should().Be(TimeSpan.FromMilliseconds(ms));
    }

    [Theory]
    [InlineData(LoadScenario.S1, 30)]
    [InlineData(LoadScenario.S2, 0)]
    [InlineData(LoadScenario.S3, 0)]
    [InlineData(LoadScenario.S4, 30)]
    [InlineData(LoadScenario.S5, 30)]
    [InlineData(LoadScenario.S6, 30)]
    public void WarmUpOnlyTheSteadyScenariosByDefault(LoadScenario scenario, int seconds)
    {
        // A warm-up replays the first load phase; for S2/S3 that would pre-load the ramp or the spike.
        Parse(["--target", "http://x", "--scenario", scenario.ToString()]).Options!.WarmUp
            .Should().Be(TimeSpan.FromSeconds(seconds));
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("10s", 10)]
    public void ReadTheWarmUp(string text, int seconds)
    {
        Parse(["--target", "http://x", "--warm-up", text]).Options!.WarmUp
            .Should().Be(TimeSpan.FromSeconds(seconds));
    }

    [Fact]
    public void AcceptNoThinkTime()
    {
        Parse(["--target", "http://x", "--think", "0"]).Options!.Think
            .Should().Be(new ThinkTime(TimeSpan.Zero, TimeSpan.Zero));
    }

    [Fact]
    public void FallBackToTheEnvironment()
    {
        var result = Parse([], new Dictionary<string, string>
        {
            ["LOAD_TARGET_URL"]       = "http://env-target:8080",
            ["LOAD_ALLOW_PRODUCTION"] = "true",
            ["LOAD_PRODUCTION_HOSTS"] = "hotdice.example.com",
            ["LOAD_ALLOWED_HOSTS"]    = "load-a.example.com,load-b.example.com",
        });

        result.IsValid.Should().BeTrue(string.Join("; ", result.Errors));
        result.Options!.Target.Should().Be(new Uri("http://env-target:8080"));
        result.Options.AllowProduction.Should().BeTrue();
        result.Options.ProductionHosts.Should().Equal("hotdice.example.com");
        result.Options.AllowedHosts.Should().Equal("load-a.example.com", "load-b.example.com");
    }

    [Fact]
    public void PreferAnArgumentOverTheEnvironment()
    {
        var result = Parse(["--allow-production", "false"], new Dictionary<string, string>
        {
            ["LOAD_TARGET_URL"]       = "http://env-target:8080",
            ["LOAD_ALLOW_PRODUCTION"] = "true",
        });

        result.Options!.AllowProduction.Should().BeFalse();
    }

    [Theory]
    [InlineData(new string[0], "--target is required")]
    [InlineData(new[] { "--target", "localhost:5000" }, "--target")]
    [InlineData(new[] { "--target", "ftp://x" }, "--target")]
    [InlineData(new[] { "--target", "http://x", "--scenario", "s9" }, "--scenario")]
    [InlineData(new[] { "--target", "http://x", "--games", "0" }, "--games")]
    [InlineData(new[] { "--target", "http://x", "--players", "1-4" }, "--players")]
    [InlineData(new[] { "--target", "http://x", "--players", "4-2" }, "--players")]
    [InlineData(new[] { "--target", "http://x", "--players", "2-9" }, "--players")]
    [InlineData(new[] { "--target", "http://x", "--duration", "15" }, "--duration")]
    [InlineData(new[] { "--target", "http://x", "--think", "3-1" }, "--think")]
    [InlineData(new[] { "--target", "http://x", "--warm-up", "soon" }, "--warm-up")]
    [InlineData(new[] { "--target", "http://x", "--allow-production", "yes" }, "--allow-production")]
    [InlineData(new[] { "--target", "http://x", "--bogus", "1" }, "--bogus")]
    [InlineData(new[] { "--target", "http://x", "--games" }, "--games")]
    [InlineData(new[] { "--target", "http://x", "stray" }, "stray")]
    [InlineData(new[] { "--target", "http://x", "--run-id", "has space" }, "--run-id")]
    public void RejectInvalidInputWithANamedError(string[] args, string expected)
    {
        var result = Parse(args);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.Contains(expected));
    }
}
