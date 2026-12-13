using FluentAssertions;
using HotDice.LoadTests.Safety;

namespace HotDice.LoadTests.Tests;

public class ProductionGuardShould
{
    private static readonly string[] NoListedHosts = [];

    [Theory]
    [InlineData("https://ca-hotdice-web-prod.kindbeach-1234.eastus.azurecontainerapps.io")]
    [InlineData("https://CA-HOTDICE-WEB-PROD.example.io/")]
    [InlineData("https://shop-prod.example.com")]
    public void RefuseAProductionLookingHostWithoutTheOptIn(string url)
    {
        var decision = ProductionGuard.Evaluate(new Uri(url), allowProduction: false, NoListedHosts);

        decision.Allowed.Should().BeFalse();
        decision.IsProduction.Should().BeTrue();
        decision.Reason.Should().Contain("allow-production");
    }

    [Fact]
    public void RefuseAListedHostWithoutTheOptIn()
    {
        var decision = ProductionGuard.Evaluate(
            new Uri("https://hotdice.example.com"), allowProduction: false, ["other.example.com", "HotDice.Example.com"]);

        decision.Allowed.Should().BeFalse();
        decision.IsProduction.Should().BeTrue();
    }

    [Fact]
    public void AllowAProductionHostOnlyWithTheExplicitOptIn()
    {
        var decision = ProductionGuard.Evaluate(
            new Uri("https://ca-hotdice-web-prod.x.azurecontainerapps.io"), allowProduction: true, NoListedHosts);

        decision.Allowed.Should().BeTrue();
        decision.IsProduction.Should().BeTrue();
    }

    [Theory]
    [InlineData("http://localhost:5000")]
    [InlineData("https://ca-hotdice-web-dev.kindbeach-1234.eastus.azurecontainerapps.io")]
    [InlineData("https://product.example.com")]
    [InlineData("https://staging.prod-like.example.com")]
    public void AllowANonProductionHost(string url)
    {
        var decision = ProductionGuard.Evaluate(new Uri(url), allowProduction: false, NoListedHosts);

        decision.Allowed.Should().BeTrue();
        decision.IsProduction.Should().BeFalse();
    }
}
