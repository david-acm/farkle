using HotDice.Domain.Feedback;
using JasperFx.Events;
using Marten;
using Marten.Events.Projections;

namespace HotDice.Application;

/// <summary>
/// #277 — the read side of feedback: one row per <see cref="FeedbackEvents.V1.FeedbackSubmitted"/>,
/// so triage can ask "what did players say about game N?" with a plain query instead of replaying
/// every <c>feedback-{sessionId}</c> stream. There is deliberately no endpoint or admin UI over it
/// yet — the table is the triage surface.
/// </summary>
/// <param name="Id">The id of the event this row was projected from (one row per submission).</param>
/// <param name="SessionId">The browser's feedback session — the stream key without its prefix.</param>
public sealed record FeedbackView(
  Guid           Id,
  string         SessionId,
  int?           GameId,
  int?           PlayerId,
  string?        Stage,
  string         Message,
  string         Sentiment,
  string?        Route,
  DateTimeOffset At);

/// <summary>
/// Projects each feedback submission into a <see cref="FeedbackView"/> document. Registered
/// <c>Inline</c> (see <c>AddHotDiceCritterStack</c>), so the row commits in the same transaction as
/// the event append — like <c>GameState</c>, no async daemon.
/// </summary>
public sealed class FeedbackViewProjection : EventProjection
{
  public FeedbackViewProjection()
  {
    // Only feedback submissions reach this projection; game events never touch it.
    IncludeType<FeedbackEvents.V1.FeedbackSubmitted>();
  }

  public override ValueTask ApplyAsync(IDocumentOperations operations, IEvent e, CancellationToken cancellation)
  {
    if (e is IEvent<FeedbackEvents.V1.FeedbackSubmitted> submitted)
      operations.Store(ToView(submitted));
    return ValueTask.CompletedTask;
  }

  internal static FeedbackView ToView(IEvent<FeedbackEvents.V1.FeedbackSubmitted> e) => new(
    e.Id,
    SessionIdOf(e.StreamKey),
    e.Data.GameId,
    e.Data.PlayerId,
    e.Data.Stage,
    e.Data.Message,
    e.Data.Sentiment,
    e.Data.Route,
    e.Data.At);

  // "feedback-{sessionId}" → "{sessionId}" (FeedbackWriter owns the prefix).
  internal static string SessionIdOf(string? streamKey) =>
    streamKey is not null && streamKey.StartsWith(FeedbackWriter.StreamPrefix, StringComparison.Ordinal)
      ? streamKey[FeedbackWriter.StreamPrefix.Length..]
      : streamKey ?? string.Empty;
}
