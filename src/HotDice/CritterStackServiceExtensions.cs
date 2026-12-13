using Ardalis.SmartEnum.SystemTextJson;
using HotDice.Application;
using HotDice.Domain.GameAggregate;
using HotDice.Features.GetGameHistory;
using JasperFx.Events;
using JasperFx.Events.Projections;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Wolverine.Marten;

namespace HotDice;

/// <summary>
/// Registers the Critter Stack write/read path (#302, ADR 0004): Marten as the PostgreSQL event
/// store with <see cref="GameState"/> as the self-aggregating snapshot, integrated with Wolverine as
/// the command bus + transactional outbox. Replaces the Eventuous <c>CommandService</c> + ESDB.
/// </summary>
public static class CritterStackServiceExtensions
{
  /// <summary>
  /// Wires Marten (event store + Inline <see cref="GameState"/> snapshot) integrated with Wolverine
  /// (command bus + transactional outbox) onto the given Postgres connection. This is the single
  /// registration the host calls to stand up the ADR 0004 write/read path.
  /// </summary>
  /// <param name="services">The service collection to register into.</param>
  /// <param name="connectionString">The Postgres connection string Marten/Wolverine use.</param>
  /// <param name="lightweight">
  /// DB-free boot paths (NSwag swagger extraction) set this: Marten never touches the schema and
  /// Wolverine runs mediator-only (no durability agents / message-store tables), so the host boots
  /// without a live Postgres. Marten still connects lazily, so no command actually runs there.
  /// </param>
  /// <returns>The same <paramref name="services"/> instance, for chaining.</returns>
  public static IServiceCollection AddHotDiceCritterStack(
    this IServiceCollection services, string connectionString, bool lightweight = false,
    params System.Reflection.Assembly[] additionalEndpointAssemblies)
  {
    services
      .AddMarten(opts =>
      {
        opts.Connection(connectionString);

        // String stream keys "game-{code}" — the int game code stays the user-facing/API identity
        // (ADR 0002). Set on a clean schema (greenfield migration).
        opts.Events.StreamIdentity = StreamIdentity.AsString;

        // GameState is the self-aggregating snapshot (Create/Apply conventions). Inline for
        // read-your-own-writes (GetGame queries it via IQuerySession).
        opts.Projections.Snapshot<GameState>(SnapshotLifecycle.Inline);

        // #391 — the game-history read model, Inline beside the snapshot so a finished game is listed
        // as soon as it commits. Rebuild it (`projections rebuild`) to back-fill older streams.
        opts.Projections.Add<GameSummaryProjection>(ProjectionLifecycle.Inline);

        // #277 — feedback read model: one FeedbackView row per FeedbackSubmitted, written in the
        // same transaction as the append. Indexed on GameId, the one question triage asks of it.
        opts.Projections.Add(new FeedbackViewProjection(), ProjectionLifecycle.Inline);
        opts.Schema.For<FeedbackView>().Index(x => x.GameId);

        // Spike-verified: STJ + the SmartEnum value converter is required for GameState to round-trip
        // as a stored document (ImmutableArray<DieValue> otherwise fails to serialize). ImmutableArray<T>
        // and the int-keyed ScoreTable round-trip cleanly under STJ.
        opts.UseSystemTextJsonForSerialization(configure: o =>
          o.Converters.Add(new SmartEnumValueConverter<DieValue, int>()));
      })
      // Marten backs Wolverine's inbox/outbox so side effects commit atomically with the event append.
      .IntegrateWithWolverine();

    services.AddWolverine(opts =>
    {
      // Required: without this (and without an [AggregateHandler] on the path) plain handlers that
      // touch IDocumentSession silently don't commit. Turns on the Marten transactional middleware.
      opts.Policies.AutoApplyTransactions();

      // #437 — retry a failed live-update push instead of dead-lettering it on the first throw.
      opts.Policies.Add(new NotificationRetryPolicy());

      // #303 — the Wolverine.HTTP game endpoints live in this (HotDice) assembly's slices.
      opts.Discovery.IncludeAssembly(typeof(CritterStackServiceExtensions).Assembly);
      foreach (var assembly in additionalEndpointAssemblies)
        opts.Discovery.IncludeAssembly(assembly);

      if (lightweight)
        opts.Durability.Mode = DurabilityMode.MediatorOnly;   // no message-store/agents at startup
      else
        // #438 (decision) — the live-update notifications ride DURABLE local queues: each envelope is
        // stored in Wolverine's inbox table (hosted by Marten, same schema) inside the command's own
        // transaction, so an update that committed but was not yet pushed survives the process stopping
        // (a deploy, a revision swap) and is delivered by the next node. Measured cost: one extra row
        // insert in the existing transaction plus one later update to mark it handled, about +0.5 ms
        // p50 per command locally. Chosen over client-side gap detection: version jumps are normal (one
        // command can append several events), so a gap is not evidence of a missed update.
        foreach (var notification in NotificationRetryPolicy.NotificationTypes)
          opts.LocalQueueFor(notification).UseDurableInbox();
    });

    return services;
  }
}
