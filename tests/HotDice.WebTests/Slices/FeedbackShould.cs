using HotDice.ApiClient;
using HotDice.ApiClient.Models;
using HotDice.Application;
using HotDice.WebTests.Harness;
using Marten;
using Microsoft.Extensions.DependencyInjection;

namespace HotDice.WebTests.Slices;

// Feedback slice (POST /api/feedback, #277): anonymous, appends a FeedbackSubmitted fact to the
// "feedback-{session}" stream. One happy path + one validation rejection (business rules aren't
// re-proven here, per the layered testing guide). The endpoint is anonymous, so an authenticated
// client is accepted just the same.
[Collection(IntegrationCollection.Name)]
public class FeedbackShould(AppFixture fixture) : IntegrationTest(fixture)
{
  [Fact]
  public async Task AcceptAnonymousFeedbackAndEchoTheSession()
  {
    var sessionId = $"sess-{Guid.NewGuid():N}";

    var response = await Client.Api.Feedback.PostAsync(new SubmitFeedbackRequest
    {
      SessionId = sessionId,
      Message   = "The dice animation is delightful",
      Sentiment = "Up",
      Route     = "/",
    });

    Assert.NotNull(response);
    Assert.Equal(sessionId, response!.SessionId);
  }

  [Fact]
  public async Task RejectAnEmptyMessage()
  {
    // #303 — the endpoint returns a typed ValidationProblem (400), which Kiota surfaces as the
    // strongly-typed HttpValidationProblemDetails rather than a bare ApiException.
    var ex = await Assert.ThrowsAsync<HttpValidationProblemDetails>(() =>
      Client.Api.Feedback.PostAsync(new SubmitFeedbackRequest
      {
        SessionId = $"sess-{Guid.NewGuid():N}",
        Message   = "   ",
        Sentiment = "Down",
      }));

    Assert.Equal(400, ex.Status);
  }

  [Fact]
  public async Task ProjectSubmissionsIntoAViewQueryableByGame()
  {
    // The read side of "gather signals" (#277): every FeedbackSubmitted is projected into a
    // FeedbackView row so triage can ask "what did players say about game N?" without replaying
    // streams. Also the proof that the event really was appended, with the context intact.
    var sessionId = $"sess-{Guid.NewGuid():N}";
    await Client.Api.Feedback.PostAsync(new SubmitFeedbackRequest
    {
      SessionId = sessionId,
      Message   = "  Pass Turn did nothing  ",
      Sentiment = "👎",
      GameId    = 4242,
      PlayerId  = 2,
      Stage     = "Keeping",
      Route     = "/games/4242",
    });
    await Client.Api.Feedback.PostAsync(new SubmitFeedbackRequest
    {
      SessionId = sessionId,
      Message   = "Love the landing page",
      Sentiment = "Up",
      Route     = "/",
    });

    await using var session = Host.Services.GetRequiredService<IDocumentStore>().QuerySession();
    var forGame = await session.Query<FeedbackView>().Where(v => v.GameId == 4242).ToListAsync();
    var all     = await session.Query<FeedbackView>().Where(v => v.SessionId == sessionId).ToListAsync();

    var view = Assert.Single(forGame);
    Assert.Equal(sessionId, view.SessionId);
    Assert.Equal("Pass Turn did nothing", view.Message);
    Assert.Equal("Down", view.Sentiment);
    Assert.Equal(2, view.PlayerId);
    Assert.Equal("Keeping", view.Stage);
    Assert.Equal("/games/4242", view.Route);
    Assert.NotEqual(default, view.At);
    Assert.Equal(2, all.Count); // one row per submission, not one per session
  }
}
