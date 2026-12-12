using System.Reflection;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace HotDice.ArchitectureTests;

/// <summary>
/// Guardrail for #293: a <c>PackageReference</c> in the core (or in HotDice.Infrastructure) must be
/// one the project's code actually compiles against. The C# compiler only records an assembly
/// reference in the output DLL when the code uses a type from it, so "the package's assembly is
/// absent from the compiled DLL's references" is a precise, cheap signal for a dead reference —
/// the kind that used to linger here after code moved out (Swashbuckle, the Azure messaging
/// clients, Mapster…).
///
/// A package that is needed but never named in code (loaded by reflection, or design-time tooling)
/// goes in <see cref="KeptWithoutACompileTimeUse"/> with the reason it stays.
/// </summary>
public class PackageReferencesShould
{
  private const string Core  = "src/HotDice/HotDice.csproj";
  private const string Infra = "src/HotDice.Infrastructure/HotDice.Infrastructure.csproj";

  /// <summary>Packages that must stay although no code names their assembly. Value = why.</summary>
  private static readonly Dictionary<(string Project, string Package), string> KeptWithoutACompileTimeUse = new()
  {
    [(Core, "WolverineFx.RuntimeCompilation")] =
      "Wolverine 6 ships no runtime compiler; it discovers this assembly by reflection for the " +
      "Dynamic codegen mode used in dev, tests, the NSwag environment and `codegen write` (ADR 0003).",
    [(Infra, "Microsoft.EntityFrameworkCore.Design")] =
      "Design-time services for `dotnet ef migrations` (the Identity schema); loaded by the EF tool, not by code.",
    [(Infra, "Azure.Identity")] =
      "IdentityDataSource uses ManagedIdentityCredential. Azure.Identity 1.21 type-forwards it to " +
      "Azure.Core, so the compiled DLL names Azure.Core, but Azure.Identity is the supported package " +
      "for the credential and is what brings Azure.Core in.",
  };

  // OpenAPI document generation is the host's job (WebApp calls AddOpenApi/MapOpenApi). These
  // packages need their own rule: Microsoft.AspNetCore.OpenApi ships a source generator that emits
  // support code into every project referencing it, so its assembly shows up in the compiled DLL
  // even when the project's own code never touches OpenAPI — the check below cannot see it is dead.
  private static readonly string[] OpenApiPackages =
    ["Microsoft.AspNetCore.OpenApi", "Microsoft.OpenApi", "Swashbuckle.AspNetCore"];

  /// <summary>Package ids whose assembly name differs from the id.</summary>
  private static string AssemblyNameOf(string packageId) =>
    packageId.StartsWith("WolverineFx", StringComparison.Ordinal)
      ? "Wolverine" + packageId["WolverineFx".Length..]
      : packageId;

  [Theory]
  [InlineData(Core, "HotDice.dll")]
  [InlineData(Infra, "HotDice.Infrastructure.dll")]
  public void OnlyNamePackagesTheCodeCompilesAgainst(string projectPath, string assemblyFile)
  {
    var referenced = Assembly
      .LoadFrom(Path.Join(AppContext.BaseDirectory, assemblyFile))
      .GetReferencedAssemblies()
      .Select(a => a.Name)
      .ToHashSet(StringComparer.OrdinalIgnoreCase);

    var unused = PackageReferencesIn(projectPath)
      .Where(id => !KeptWithoutACompileTimeUse.ContainsKey((projectPath, id)))
      .Where(id => !referenced.Contains(AssemblyNameOf(id)))
      .ToList();

    // Joined so the failure names every dead reference, not just the first.
    string.Join(", ", unused).Should().BeEmpty(
      $"every PackageReference in {projectPath} must be used by its code — remove the dead " +
      "reference, or, if it is loaded by reflection/tooling, add it to KeptWithoutACompileTimeUse with the reason");
  }

  [Theory]
  [InlineData(Core)]
  [InlineData(Infra)]
  public void LeaveOpenApiGenerationToTheHost(string projectPath)
  {
    PackageReferencesIn(projectPath).Intersect(OpenApiPackages)
      .Should().BeEmpty($"{projectPath} serves no OpenAPI document — only the WebApp host does");
  }

  [Fact]
  public void NotKeepExemptionsForPackagesTheProjectNoLongerReferences()
  {
    KeptWithoutACompileTimeUse.Keys
      .Where(k => !PackageReferencesIn(k.Project).Contains(k.Package))
      .Should().BeEmpty("a stale exemption hides nothing useful — drop it once the package is gone");
  }

  private static IReadOnlyList<string> PackageReferencesIn(string projectPath) =>
    XDocument.Load(Path.Join(RepositoryRoot(), projectPath))
      .Descendants("PackageReference")
      .Select(e => e.Attribute("Include")!.Value)
      .ToList();

  private static string RepositoryRoot()
  {
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Join(dir.FullName, "HotDice.sln")))
      dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("HotDice.sln not found above the test output directory");
  }
}
