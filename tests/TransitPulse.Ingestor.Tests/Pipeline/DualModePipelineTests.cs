using Microsoft.Extensions.Logging.Abstractions;
using TransitPulse.Domain;
using TransitPulse.Ingestor.Pipeline;

namespace TransitPulse.Ingestor.Tests.Pipeline;

public sealed class DualModePipelineTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(5);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Dual_mode_runs_only_live_sources_until_switched_to_replay()
    {
        var live = ScriptedSource.Writing("hsl", count: 10_000);
        var replay = new OneShotSource("replay", count: 3);
        var sink = new RecordingSink();
        var mode = new MemorySourceModeController(DemoSourceProtocol.Live);
        using var pipeline = new IngestionPipeline(
            [live, replay],
            sink,
            TimeProvider.System,
            new FeedMetrics(TestMeters.Create(), TimeProvider.System),
            NullLogger<IngestionPipeline>.Instance,
            [mode]);

        await pipeline.StartAsync(Ct);
        await WaitUntilAsync(() => sink.Records.Count >= 5);
        Assert.All(sink.Records, record => Assert.Equal("hsl", record.FeedId));

        mode.Request(DemoSourceProtocol.Replay);
        await WaitUntilAsync(() => sink.Records.Any(record => record.FeedId == "replay"));
        await WaitUntilAsync(() => mode.Status == DemoSourceProtocol.ReplayComplete);

        await pipeline.StopAsync(Ct);
        Assert.Contains(sink.Records, record => record.FeedId == "replay");
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(_timeout);
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    /// <summary>Source that writes <paramref name="count"/> records once and returns (no restart loop needed).</summary>
    private sealed class OneShotSource(string feedId, int count) : IFeedSource
    {
        public string FeedId { get; } = feedId;

        public TimeSpan? MaxSilence => null;

        public async Task RunAsync(System.Threading.Channels.ChannelWriter<RawRecord> output, CancellationToken cancellationToken)
        {
            for (var i = 0; i < count; i++)
            {
                await output.WriteAsync(ScriptedSource.Record(FeedId, i), cancellationToken);
            }
        }
    }
}
