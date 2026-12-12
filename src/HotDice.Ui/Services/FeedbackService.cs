using Microsoft.JSInterop;
using HotDice.ApiClient;
using KiotaFeedbackRequest = HotDice.ApiClient.Models.SubmitFeedbackRequest;

namespace HotDice.Ui.Services;

// #277 — adapter over the generated Kiota client for the feedback endpoint. Owns the per-browser
// feedback session id (localStorage), so the caller only supplies the message + context.
public sealed class FeedbackService(HotDiceApiClient client, IJSRuntime js, ILogger<FeedbackService> logger)
  : IFeedbackService
{
  private const string SessionStorageKey = "farkle:feedbackSessionId";

  public async Task SubmitFeedbackAsync(string message, string sentiment, FeedbackContext context)
  {
    var sessionId = await GetOrCreateSessionIdAsync();

    await client.Api.Feedback.PostAsync(new KiotaFeedbackRequest
    {
      SessionId = sessionId,
      Message   = message,
      Sentiment = sentiment,
      GameId    = context.GameId,
      PlayerId  = context.PlayerId,
      Stage     = context.Stage,
      Route     = context.Route,
    });

    logger.LogDebug("Feedback submitted (session {SessionId}, game {GameId})", sessionId, context.GameId);
  }

  // One stream per browser: reuse the stored id, or mint + persist a new one (dashless so the
  // "Feedback-{id}" stream key stays simple).
  private async Task<string> GetOrCreateSessionIdAsync()
  {
    var existing = await js.InvokeAsync<string?>("localStorage.getItem", SessionStorageKey);
    if (!string.IsNullOrEmpty(existing)) return existing;

    var id = Guid.NewGuid().ToString("N");
    await js.InvokeVoidAsync("localStorage.setItem", SessionStorageKey, id);
    return id;
  }
}
