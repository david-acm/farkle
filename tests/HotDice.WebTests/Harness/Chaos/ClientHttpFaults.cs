using System.Collections.Concurrent;

namespace HotDice.WebTests.Harness.Chaos;

/// <summary>
/// #424 — fault seam F3/F4 on the client side of the wire: holds the <em>response</em> of one matching
/// request after the server has answered it, so the snapshot it carries is already fixed while other
/// updates reach the store. That is a slow network on the way back, which is what lets a restore GET or
/// a command response arrive after a newer broadcast.
/// </summary>
public sealed class ClientHttpFaults(HttpMessageHandler inner) : DelegatingHandler(inner)
{
  private readonly ConcurrentQueue<(Func<HttpRequestMessage, bool> Match, HeldResponse Held)> _holds = new();
  private readonly ConcurrentQueue<string> _requests = new();

  /// <summary>Holds the response of the next request that matches.</summary>
  public HeldResponse HoldResponse(Func<HttpRequestMessage, bool> match)
  {
    var held = new HeldResponse();
    _holds.Enqueue((match, held));
    return held;
  }

  /// <summary>How many requests matched, sent or held.</summary>
  public int Count(Func<string, bool> requestLine) => _requests.Count(requestLine);

  public static Func<HttpRequestMessage, bool> GameRead(int gameId) =>
    r => r.Method == HttpMethod.Get && r.RequestUri!.AbsolutePath == $"/api/games/{gameId}";

  public static Func<HttpRequestMessage, bool> Command(string segment) =>
    r => r.Method == HttpMethod.Post && r.RequestUri!.AbsolutePath.EndsWith($"/{segment}", StringComparison.Ordinal);

  public static string GameReadLine(int gameId) => $"GET /api/games/{gameId}";

  protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
  {
    _requests.Enqueue($"{request.Method} {request.RequestUri!.AbsolutePath}");
    var held = TakeHold(request);
    var response = await base.SendAsync(request, ct);
    if (held is not null)
    {
      // Buffer the body first: the server's answer is complete before the hold starts.
      await response.Content.LoadIntoBufferAsync(ct);
      await held.WaitForReleaseAsync(ct);
    }

    return response;
  }

  private HeldResponse? TakeHold(HttpRequestMessage request)
  {
    lock (_holds)
    {
      var pending = _holds.ToArray();
      var match = Array.FindIndex(pending, h => !h.Held.Taken && h.Match(request));
      if (match < 0) return null;
      pending[match].Held.Taken = true;
      return pending[match].Held;
    }
  }
}

/// <summary>A held response; <see cref="Reached"/> completes once the server answered and it waits.</summary>
public sealed class HeldResponse : IDisposable
{
  private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
  private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

  internal bool Taken { get; set; }
  public Task Reached => _reached.Task;

  internal Task WaitForReleaseAsync(CancellationToken ct)
  {
    _reached.TrySetResult();
    return _released.Task.WaitAsync(ct);
  }

  public void Release() => _released.TrySetResult();

  /// <summary>Lets the held request fail instead of answer, as a dropped connection would.</summary>
  public void Fail() => _released.TrySetException(new HttpRequestException("Injected: the connection dropped before the answer arrived"));

  public void Dispose() => Release();
}
