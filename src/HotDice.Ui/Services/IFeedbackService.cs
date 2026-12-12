namespace HotDice.Ui.Services;

// #277 — submits user feedback to POST /api/feedback (anonymous). The feedback session id (the
// feedback-{sessionId} stream key) is generated once and persisted in localStorage, so a browser's
// submissions accumulate in one stream over time.
public interface IFeedbackService
{
  Task SubmitFeedbackAsync(string message, string sentiment, FeedbackContext context);
}

// The "auto-context" attached to a submission so triage knows where the user was without them
// typing it: which game and seat (null outside a game), what stage the game was in, and the route.
// Synthetic ids only — never a display name.
public sealed record FeedbackContext(int? GameId, int? PlayerId, string? Stage, string? Route);
