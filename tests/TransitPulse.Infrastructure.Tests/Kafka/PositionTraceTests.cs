using System.Diagnostics;
using System.Text;
using Confluent.Kafka;
using TransitPulse.Infrastructure.Kafka;

namespace TransitPulse.Infrastructure.Tests.Kafka;

public sealed class PositionTraceTests
{
    private static ConsumeResult<string, byte[]> Read(Headers? headers) => new()
    {
        Topic = "positions.raw",
        Partition = 2,
        Offset = 41,
        Message = new Message<string, byte[]> { Headers = headers },
    };

    [Fact]
    public void Forward_preserves_other_headers_and_connects_both_consumers_to_the_producer()
    {
        using var source = new ActivitySource("Test.PositionTrace");
        using var listener = new ActivityListener
        {
            ShouldListenTo = candidate => candidate == source,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        using var producer = source.StartActivity("enqueue", ActivityKind.Producer)!;
        var input = new Headers { { "other", [1] }, { "traceparent", Encoding.ASCII.GetBytes(producer.Id!) } };
        using var processor = PositionTrace.Consume(source, "process", Read(input));
        Assert.NotNull(processor);
        Assert.Equal(producer.SpanId, processor.ParentSpanId);
        var output = PositionTrace.Forward(input, processor);
        Assert.NotNull(output);
        Assert.Equal(2, output.Count);
        Assert.Equal(input.GetLastBytes("other"), output.GetLastBytes("other"));
        Assert.Equal(producer.Id, Encoding.ASCII.GetString(input.GetLastBytes("traceparent")));
        using var worker = PositionTrace.Consume(source, "buffer", Read(output));
        Assert.NotNull(worker);
        Assert.Equal(processor.SpanId, worker.ParentSpanId);
        Assert.Equal(producer.TraceId, worker.TraceId);
    }

    [Fact]
    public void Missing_malformed_or_unsampled_parents_never_create_a_consumer_span()
    {
        using var source = new ActivitySource("Test.InvalidTrace");
        using var listener = new ActivityListener
        {
            ShouldListenTo = candidate => candidate == source,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        Assert.Null(PositionTrace.Consume(source, "process", Read(null)));
        var unsampled = Encoding.ASCII.GetBytes("00-0123456789abcdef0123456789abcdef-0123456789abcdef-00");
        foreach (var bytes in new byte[][] { [], new byte[55], unsampled })
        {
            var headers = new Headers { { "traceparent", bytes } };
            Assert.Null(PositionTrace.Consume(source, "process", Read(headers)));
            Assert.Same(headers, PositionTrace.Forward(headers, null));
        }
    }
}
