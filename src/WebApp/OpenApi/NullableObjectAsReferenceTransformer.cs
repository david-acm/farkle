using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace WebApp.OpenApi;

/// <summary>
/// Emits a nullable object-valued property as a plain <c>$ref</c> instead of the
/// <c>oneOf: [{ type: null }, { $ref }]</c> the built-in generator writes for it.
///
/// Kiota (the generated <c>HotDice.ApiClient</c>) turns that discriminator-less <c>oneOf</c> into a
/// composed-type wrapper whose factory never fills either member, so the value always reached the
/// client empty — the winner of a finished game was lost after a reload. A plain <c>$ref</c> gives
/// Kiota an ordinary (already nullable) model property. Only the document changes: the JSON on the
/// wire is identical (<c>null</c> or the object), so a client generated from the old document keeps
/// working.
/// </summary>
internal sealed class NullableObjectAsReferenceTransformer : IOpenApiDocumentTransformer
{
  public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context,
    CancellationToken cancellationToken)
  {
    foreach (var schema in document.Components?.Schemas?.Values.OfType<OpenApiSchema>() ?? [])
    {
      if (schema.Properties is not { } properties) continue;

      foreach (var (name, property) in properties.ToArray())
      {
        if (AsNullableReference(property) is { } reference)
          properties[name] = reference;
      }
    }

    return Task.CompletedTask;
  }

  // oneOf of exactly { type: null } and one $ref → that $ref; anything else → null (left alone).
  private static IOpenApiSchema? AsNullableReference(IOpenApiSchema property)
  {
    if (property.OneOf is not { Count: 2 } oneOf) return null;

    var reference = oneOf.OfType<OpenApiSchemaReference>().SingleOrDefault();
    var hasNull   = oneOf.Any(s => s is not OpenApiSchemaReference && s.Type == JsonSchemaType.Null);
    return hasNull ? reference : null;
  }
}
