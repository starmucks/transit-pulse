namespace TransitPulse.Worker.Alerts;

/// <summary>Configuration section <c>AlertDispatch</c> for the outbound alert outbox worker.</summary>
internal sealed class AlertDispatchOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "AlertDispatch";

    /// <summary>How often the dispatcher polls due outbox rows.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Maximum pending rows processed per tick.</summary>
    public int BatchSize { get; set; } = 50;

    /// <summary>How long Redis holds a successful send claim (C4 dedup window).</summary>
    public TimeSpan DedupTtl { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// Short lease while a send is in flight (Postgres <c>lease_until</c> and Redis SET NX TTL before extend).
    /// </summary>
    public TimeSpan ProcessingLease { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Base delay for exponential backoff after a failed send.</summary>
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Cap for backoff delay.</summary>
    public TimeSpan RetryMaxDelay { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Attempts after which the row is marked <c>failed</c> instead of pending retry.</summary>
    public int MaxAttempts { get; set; } = 8;
}
