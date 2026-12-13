using System.Diagnostics;
using System.Text;
using Confluent.Kafka;

namespace TransitPulse.Infrastructure.Kafka;

/// <summary>W3C trace context for sampled position messages on both Kafka hops.</summary>
public static class PositionTrace
{
    private const string Header = "traceparent";

    /// <summary>Continue a sampled remote trace. Legacy or malformed headers never start a new trace.</summary>
    public static Activity? Consume(ActivitySource source, string operation, ConsumeResult<string, byte[]> result)
    {
        if (result.Message.Headers?.TryGetLastBytes(Header, out var bytes) != true ||
            bytes is not { Length: 55 } ||
            !ActivityContext.TryParse(Encoding.ASCII.GetString(bytes), null, isRemote: true, out var parent) ||
            (parent.TraceFlags & ActivityTraceFlags.Recorded) == 0)
        {
            return null;
        }

        var span = source.StartActivity(operation, ActivityKind.Consumer, parent);
        span?.SetTag("messaging.destination.name", result.Topic);
        span?.SetTag("messaging.destination.partition.id", result.Partition.Value);
        span?.SetTag("messaging.kafka.offset", result.Offset.Value);
        return span;
    }

    /// <summary>Replace the parent for the next consumer without mutating the input message.</summary>
    public static Headers? Forward(Headers? input, Activity? span)
    {
        if (span?.Id is not { } id)
        {
            return input;
        }

        var output = new Headers();
        if (input is not null)
        {
            foreach (var header in input)
            {
                if (header.Key != Header)
                {
                    output.Add(header);
                }
            }
        }

        output.Add(Header, Encoding.ASCII.GetBytes(id));
        return output;
    }
}
