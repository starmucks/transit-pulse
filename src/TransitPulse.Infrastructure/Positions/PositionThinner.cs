namespace TransitPulse.Infrastructure.Positions;

/// <summary>
/// Keeps at most one warm position per vehicle inside a wall of event time (ADR-0015). Callers check
/// <see cref="ShouldKeep"/> then <see cref="Record"/> when buffering a point so later messages in the same flush window
/// are thinned; a failed flush keeps both the buffer and these records for retry.
/// </summary>
public sealed class PositionThinner
{
    /// <summary>
    /// A step this far backward in observation time forgets the vehicle's window. Demo Live↔Replay (and a restarted
    /// archive hour) re-sends the same vehicles from the window start; without a reset every point would stay thinned
    /// after <c>ClearHotMap</c> wiped Redis while this in-memory state survived.
    /// </summary>
    public static readonly TimeSpan RewindReset = TimeSpan.FromMinutes(2);

    private readonly TimeSpan _minInterval;
    private readonly Dictionary<(string FeedId, string VehicleId), DateTimeOffset> _lastWritten = new();

    /// <summary>Creates a thinner.</summary>
    /// <param name="minInterval">Minimum event-time gap between kept points for the same vehicle; must be positive.</param>
    public PositionThinner(TimeSpan minInterval)
    {
        if (minInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(minInterval), minInterval, "Must be positive.");
        }

        _minInterval = minInterval;
    }

    /// <summary>
    /// Whether <paramref name="observedAt"/> is far enough after the last successfully recorded point for this vehicle.
    /// Out-of-order or equal timestamps inside the window are rejected. A large rewind resets the window.
    /// </summary>
    public bool ShouldKeep(string feedId, string vehicleId, DateTimeOffset observedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(feedId);
        ArgumentException.ThrowIfNullOrWhiteSpace(vehicleId);

        var key = (feedId, vehicleId);
        if (!_lastWritten.TryGetValue(key, out var last))
        {
            return true;
        }

        if (last - observedAt >= RewindReset)
        {
            _lastWritten.Remove(key);
            return true;
        }

        return observedAt >= last + _minInterval;
    }

    /// <summary>Remembers a point that was written to storage so later points inside the window are skipped.</summary>
    public void Record(string feedId, string vehicleId, DateTimeOffset observedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(feedId);
        ArgumentException.ThrowIfNullOrWhiteSpace(vehicleId);
        _lastWritten[(feedId, vehicleId)] = observedAt;
    }
}
