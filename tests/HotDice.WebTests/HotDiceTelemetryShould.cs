using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Trace;
using WebApp.Telemetry;
using Xunit;

namespace HotDice.WebTests;

// #295 — with telemetry on, every span from the Critter Stack sources is recorded. Names the old
// Eventuous noise filter dropped (handler.* / checkpoint*) are recorded too: nothing on the current
// stack emits them, so the filter was removed and the sampler is AlwaysOn.
public class HotDiceTelemetryShould
{
  [Theory]
  [InlineData("Marten", "marten.connection")]
  [InlineData("Wolverine", "handler.TableChanged")]
  [InlineData("Wolverine", "checkpoint.write")]
  public void RecordEverySpanFromTheCritterStackSources(string source, string spanName)
  {
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddHotDiceTelemetry(
      "InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=http://127.0.0.1:9/");
    using var provider = services.BuildServiceProvider();
    _ = provider.GetRequiredService<TracerProvider>(); // starts listening to the configured sources

    using var activitySource = new ActivitySource(source);
    using var activity = activitySource.StartActivity(spanName);

    Assert.NotNull(activity);
    Assert.True(activity!.Recorded);
  }
}
