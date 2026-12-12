# Regenerating `swagger.json` + the Kiota API client

`src/WebApp.Client/swagger.json` and `src/HotDice.ApiClient/**` are **generated —
never hand-edit them**. Regenerate and commit after any change to the HTTP
contract (`src/HotDice.Contracts/HttpRequests.cs` / `HttpResponses.cs`). CI's
`verify-generated` job fails if the committed output differs from a fresh
regeneration.

The Kiota client is a **single shared client** consumed by both `WebApp.Client`
and `HotDice.WebTests`, so there's one regeneration command for all consumers.

## Steps

1. Edit the DTO in `src/HotDice.Contracts/HttpResponses.cs` (or `HttpRequests.cs`).
   > **New or removed endpoint?** Run the Wolverine codegen first
   > (`dotnet run --project src/WebApp --no-launch-profile -- codegen write`, see `CLAUDE.md`) and
   > rebuild. The committed `Internal/Generated/.../GeneratedHttpEndpointRegistry.cs` is compiled into
   > the host and is what the OpenAPI boot lists, so a route missing from it is silently missing from
   > `swagger.json` too (found while adding the AbandonGame slice, #392).
2. Regenerate `swagger.json`. Since #303 this is emitted by ASP.NET's built-in OpenAPI
   generator (`Microsoft.Extensions.ApiDescription.Server`), which **boots the host**, so a
   reachable Postgres is required (Marten + Identity). Point `ConnectionStrings:Identity` at one:
   ```bash
   ConnectionStrings__Identity="Host=localhost;Port=5432;Database=farkle_marten;Username=postgres;Password=changeit" \
     dotnet build src/WebApp/WebApp.csproj -p:GenerateSwagger=true
   ```
   > **Adding or removing an endpoint?** Run `codegen write` first (see CLAUDE.md, *Generated Files
   > Policy*). The document is extracted from the host's committed static Wolverine codegen, so a new
   > endpoint that isn't in `src/WebApp/Internal/Generated` yet is silently missing from `swagger.json`.
3. Regenerate the Kiota client (clean first so a removed path/schema can't leave an orphan):
   ```bash
   dotnet tool restore
   cd src/HotDice.ApiClient && rm -rf Api Models && dotnet kiota generate \
     -l CSharp -d ../WebApp.Client/swagger.json \
     -c HotDiceApiClient -n HotDice.ApiClient -o . \
     && cd -
   ```
4. Commit the regenerated `swagger.json` + `HotDice.ApiClient/`.

> **Nullable object properties.** The built-in generator writes a nullable object property
> (e.g. `WinnerResponse? Winner`) as `oneOf: [{ type: null }, { $ref }]`, which Kiota 1.31.1 turns
> into a composed wrapper it never fills — the value silently arrives empty. `src/WebApp/OpenApi/
> NullableObjectAsReferenceTransformer.cs` rewrites such properties to a plain `$ref`, so Kiota emits
> an ordinary (nullable) model property. The JSON on the wire is unaffected. Guarded by
> `tests/HotDice.WebTests/CrossCutting/OpenApiDocumentShould.cs`.

> Kiota is pinned to `1.31.1` in `.config/dotnet-tools.json`. The tooling needs
> the **.NET 8 SDK** in addition to .NET 10 — in restricted sandboxes install
> both per [`remote-sessions.md`](remote-sessions.md).
