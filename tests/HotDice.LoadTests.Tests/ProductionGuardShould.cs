using FluentAssertions;
using HotDice.LoadTests.Safety;

namespace HotDice.LoadTests.Tests;

public class ProductionGuardShould
{
    // The live app: named "dev", with no "-prod" anywhere in it.
    private const string LiveHost = "ca-hotdice-web-dev.bluetree-017e5a60.eastus2.azurecontainerapps.io";

    private static readonly string[] None = [];

    private static GuardDecision Evaluate(
        string url, bool allowProduction = false, string[]? productionHosts = null, string[]? allowedHosts = null) =>
        ProductionGuard.Evaluate(new Uri(url), allowProduction, productionHosts ?? None, allowedHosts ?? None);

    [Fact]
    public void RefuseTheLiveAppWithoutTheOptIn()
    {
        var decision = Evaluate($"https://{LiveHost}");

        decision.Allowed.Should().BeFalse();
        decision.IsProduction.Should().BeTrue();
        decision.Reason.Should().Contain("allow-production");
    }

    [Fact]
    public void RefuseTheLiveAppEvenWhenSomeoneAllowListsIt()
    {
        var decision = Evaluate($"https://{LiveHost.ToUpperInvariant()}/", allowedHosts: [LiveHost]);

        decision.Allowed.Should().BeFalse();
        decision.IsProduction.Should().BeTrue();
    }

    [Fact]
    public void AllowTheLiveAppOnlyWithTheExplicitOptIn()
    {
        var decision = Evaluate($"https://{LiveHost}", allowProduction: true);

        decision.Allowed.Should().BeTrue();
        decision.IsProduction.Should().BeTrue();
    }

    [Theory]
    [InlineData("https://ca-hotdice-web-prod.kindbeach-1234.eastus.azurecontainerapps.io")]
    [InlineData("https://shop-prod.example.com")]
    public void TreatAProdNamedHostAsProduction(string url)
    {
        var decision = Evaluate(url, allowedHosts: [new Uri(url).Host]);

        decision.Allowed.Should().BeFalse();
        decision.IsProduction.Should().BeTrue();
    }

    [Fact]
    public void TreatAListedHostAsProduction()
    {
        var decision = Evaluate("https://hotdice.example.com",
            productionHosts: ["other.example.com", "HotDice.Example.com"], allowedHosts: ["hotdice.example.com"]);

        decision.Allowed.Should().BeFalse();
        decision.IsProduction.Should().BeTrue();
    }

    [Theory]
    [InlineData("https://ca-hotdice-web-load.calmsea-99.eastus2.azurecontainerapps.io")]
    [InlineData("https://staging.example.com")]
    [InlineData("http://10.0.0.5:8080")]
    public void FailClosedOnAnyOtherRemoteHost(string url)
    {
        var decision = Evaluate(url);

        decision.Allowed.Should().BeFalse();
        decision.IsProduction.Should().BeFalse();
        decision.Reason.Should().Contain("allowed-hosts");
    }

    [Fact]
    public void AllowARemoteHostThatIsAllowListedForLoad()
    {
        var decision = Evaluate("https://ca-hotdice-web-load.calmsea-99.eastus2.azurecontainerapps.io",
            allowedHosts: ["CA-HOTDICE-WEB-LOAD.calmsea-99.eastus2.azurecontainerapps.io"]);

        decision.Allowed.Should().BeTrue();
        decision.IsProduction.Should().BeFalse();
    }

    [Theory]
    [InlineData("http://localhost:5157")]
    [InlineData("http://127.0.0.1:5000")]
    [InlineData("http://[::1]:5000")]
    public void AllowLoopbackWithoutAList(string url)
    {
        var decision = Evaluate(url);

        decision.Allowed.Should().BeTrue();
        decision.IsProduction.Should().BeFalse();
    }
}
