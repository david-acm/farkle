using System.Text.Json.Nodes;
using Alba;
using HotDice.WebTests.Harness;

namespace HotDice.WebTests.CrossCutting;

// The committed swagger.json (and the Kiota client generated from it) comes from this document. A
// nullable object property must be a plain $ref: Kiota turns the generator's default
// `oneOf: [{type: null}, {$ref}]` into a composed wrapper it never fills, which silently dropped the
// winner of a finished game on every HTTP read.
[Collection(IntegrationCollection.Name)]
public class OpenApiDocumentShould(AppFixture fixture) : IntegrationTest(fixture)
{
  [Theory]
  [InlineData("GameStateResponse")]
  [InlineData("PassTurnResponse")]
  [InlineData("PlayerAbandonedResponse")]
  public async Task DescribeTheNullableWinnerAsAPlainReference(string schema)
  {
    var result = await Host.Scenario(s => s.Get.Url("/openapi/v1.json"));
    var document = JsonNode.Parse(await result.ReadAsTextAsync())!;

    var winner = document["components"]!["schemas"]![schema]!["properties"]!["winner"]!;

    Assert.Equal("#/components/schemas/WinnerResponse", (string?)winner["$ref"]);
    Assert.Null(winner["oneOf"]);
  }

  // No property anywhere in the document may fall back to the shape Kiota cannot read.
  [Fact]
  public async Task LeaveNoNullableOneOfReference()
  {
    var result = await Host.Scenario(s => s.Get.Url("/openapi/v1.json"));
    var document = JsonNode.Parse(await result.ReadAsTextAsync())!;

    Assert.Empty(NullableOneOfReferences(document, "#"));
  }

  private static IEnumerable<string> NullableOneOfReferences(JsonNode? node, string path)
  {
    switch (node)
    {
      case JsonObject obj:
        if (obj["oneOf"] is JsonArray oneOf
            && oneOf.Any(s => (string?)s?["type"] == "null")
            && oneOf.Any(s => s?["$ref"] is not null))
          yield return path;
        foreach (var (key, child) in obj)
          foreach (var hit in NullableOneOfReferences(child, $"{path}/{key}"))
            yield return hit;
        break;
      case JsonArray array:
        for (var i = 0; i < array.Count; i++)
        {
          foreach (var hit in NullableOneOfReferences(array[i], $"{path}/{i}"))
            yield return hit;
        }

        break;
    }
  }
}
