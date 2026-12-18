namespace TransitPulse.Ingestor.Pipeline;

/// <summary>
/// Optional Live↔Replay gate used only in <c>Ingestor:Mode=dual</c>. When absent, the pipeline runs every registered
/// source for the life of the process (archive / full / replay).
/// </summary>
internal interface ISourceModeController
{
    /// <summary>Current desired mode and command epoch (epoch bumps on every UI switch).</summary>
    SourceModeSnapshot Snapshot { get; }

    /// <summary>Publishes status for the API/UI (<c>live</c>, <c>replay</c>, <c>replay-complete</c>, <c>switching</c>).</summary>
    void SetStatus(string status);

    /// <summary>Completes when <see cref="Snapshot"/> differs from <paramref name="seen"/>.</summary>
    Task WaitForChangeAsync(SourceModeSnapshot seen, CancellationToken cancellationToken);

    /// <summary>Marks replay as finished and idle until the next desired-mode change.</summary>
    void NotifyReplayComplete();
}

/// <summary>Desired source mode plus the switch epoch that woke the Ingestor.</summary>
/// <param name="Mode"><c>live</c> or <c>replay</c>.</param>
/// <param name="Epoch">Monotonic counter from Redis; changes on every UI request.</param>
internal readonly record struct SourceModeSnapshot(string Mode, long Epoch);
