using System.Linq;
using FluentAssertions;
using Xunit;
using static HotDice.ArchitectureTests.ArchitectureModel;

namespace HotDice.ArchitectureTests;

/// <summary>
/// #424 — the chaos fault seams (hub, notification, commit and client-HTTP faults) live in the test
/// harness only, so nothing can switch one on in production by configuration. Production assemblies
/// must neither reference the integration-test assembly nor depend on, or define, a Chaos* type.
/// </summary>
public class ChaosIsolationShould
{
  private const string TestHarnessNamespace = "HotDice.WebTests";

  private static readonly string[] ProductionAssemblies =
    [CoreAsm, SharedAsm, ApiClientAsm, InfraAsm, HostAsm, UiAsm];

  [Fact]
  public void KeepProductionAssembliesFromReferencingTheTestHarness()
  {
    _ = Model; // loads the production assemblies
    var loaded = System.AppDomain.CurrentDomain.GetAssemblies()
      .Where(a => ProductionAssemblies.Contains(a.GetName().Name))
      .ToList();

    loaded.Should().NotBeEmpty("the architecture model loads the production assemblies");
    loaded.SelectMany(a => a.GetReferencedAssemblies().Select(r => $"{a.GetName().Name} -> {r.Name}"))
      .Where(edge => edge.EndsWith(TestHarnessNamespace, System.StringComparison.Ordinal))
      .Should().BeEmpty("production code must never reference the test assembly that holds the fault seams");
  }

  [Fact]
  public void KeepProductionTypesFromDependingOnTheFaultSeams()
  {
    ForbiddenDependencies(t => ProductionAssemblies.Contains(t.Assembly.Name), TestHarnessNamespace)
      .Should().BeEmpty("the chaos fault seams are registered by test hosts only");
  }

  [Fact]
  public void KeepChaosTypesOutOfProduction()
  {
    Model.Types
      .Where(t => ProductionAssemblies.Contains(t.Assembly.Name) && t.Name.StartsWith("Chaos", System.StringComparison.Ordinal))
      .Select(t => t.FullName)
      .Should().BeEmpty("a Chaos* type in production could be switched on by configuration");
  }
}
