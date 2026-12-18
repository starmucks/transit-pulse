namespace TransitPulse.Domain;

/// <summary>
/// Shared Redis keys and values for the Aspire/demo Live↔Replay source switch (UI → API → Ingestor).
/// </summary>
public static class DemoSourceProtocol
{
    /// <summary>Desired source written by the API; Ingestor watches this key.</summary>
    public const string DesiredKey = "transitpulse:demo:source";

    /// <summary>Status written by the Ingestor for the UI (<c>live</c>, <c>replay</c>, <c>replay-complete</c>, <c>switching</c>).</summary>
    public const string StatusKey = "transitpulse:demo:source:status";

    /// <summary>
    /// Monotonic counter incremented on every UI switch request so a second <c>replay</c> after
    /// <c>replay-complete</c> still wakes the Ingestor.
    /// </summary>
    public const string EpochKey = "transitpulse:demo:source:epoch";

    /// <summary>Live city feeds into Kafka.</summary>
    public const string Live = "live";

    /// <summary>Archive replay into Kafka.</summary>
    public const string Replay = "replay";

    /// <summary>Ingestor is stopping one set of sources and starting the other.</summary>
    public const string Switching = "switching";

    /// <summary>Replay window finished; waiting for the next desired-mode change.</summary>
    public const string ReplayComplete = "replay-complete";

    /// <summary>City feed ids whose Redis GEO / vehicle hashes the API clears on a switch.</summary>
    public static readonly string[] MapFeedIds = ["hsl", "entur-sky", "mbta"];
}
