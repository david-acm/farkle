using System.Net.Http.Json;

namespace HotDice.WebTests.Harness.Chaos;

/// <summary>
/// #424 phase 2 — a thin client for Toxiproxy's REST API (the control port, 8474): create a proxy,
/// cut it, and add or remove toxics. Hand-rolled over HttpClient rather than another package: the
/// experiments use five calls.
/// </summary>
public sealed class ToxiproxyControl(HttpClient http) : IDisposable
{
  public async Task CreateProxyAsync(string name, string listen, string upstream) =>
    (await http.PostAsJsonAsync("/proxies", new { name, listen, upstream, enabled = true })).EnsureSuccessStatusCode();

  /// <summary>Cuts (false) or restores (true) every connection through the proxy, open ones included.</summary>
  public async Task SetEnabledAsync(string proxy, bool enabled) =>
    (await http.PostAsJsonAsync($"/proxies/{proxy}", new { enabled })).EnsureSuccessStatusCode();

  /// <summary>Adds a toxic (latency, reset_peer, timeout, …) to the proxy's downstream or upstream.</summary>
  public async Task AddToxicAsync(string proxy, string name, string type, object attributes, string stream = "downstream") =>
    (await http.PostAsJsonAsync($"/proxies/{proxy}/toxics",
      new { name, type, stream, toxicity = 1.0, attributes })).EnsureSuccessStatusCode();

  public async Task RemoveToxicAsync(string proxy, string name) =>
    (await http.DeleteAsync($"/proxies/{proxy}/toxics/{name}")).EnsureSuccessStatusCode();

  /// <summary>Enables every proxy and removes every toxic: the clean slate each experiment starts from.</summary>
  public async Task ResetAsync() =>
    (await http.PostAsync("/reset", content: null)).EnsureSuccessStatusCode();

  public void Dispose() => http.Dispose();
}
