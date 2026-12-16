namespace TransitPulse.Processor;

/// <summary>
/// Keeps Kafka partitions within a bounded event-time lead so the process-wide bunching buffer cannot grow without
/// bound when librdkafka fetches unevenly across partitions.
/// </summary>
/// <remarks>
/// The bunching watermark is the slowest active partition. Partitions that race ahead only enlarge the pending
/// observation set that every Redis checkpoint must serialize. Pausing those partitions until the others catch up
/// keeps checkpoint size and save latency bounded under ×10 replay.
/// </remarks>
internal sealed class EventTimePartitionPacer
{
    private readonly TimeSpan _pauseSkew;
    private readonly TimeSpan _resumeSkew;
    private readonly HashSet<int> _paused = [];

    public EventTimePartitionPacer(TimeSpan pauseSkew, TimeSpan resumeSkew)
    {
        if (pauseSkew < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(pauseSkew), pauseSkew, "Pause skew must not be negative.");
        }

        if (resumeSkew < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(resumeSkew), resumeSkew, "Resume skew must not be negative.");
        }

        if (pauseSkew > TimeSpan.Zero && resumeSkew > pauseSkew)
        {
            throw new ArgumentException("Resume skew must not exceed pause skew.", nameof(resumeSkew));
        }

        _pauseSkew = pauseSkew;
        _resumeSkew = resumeSkew;
    }

    /// <summary>Whether pacing is active. A zero pause skew disables it.</summary>
    public bool Enabled => _pauseSkew > TimeSpan.Zero;

    /// <summary>Partitions currently held by this pacer.</summary>
    public int PausedCount => _paused.Count;

    /// <summary>Paused partition ids in ascending order.</summary>
    public IReadOnlyList<int> PausedPartitions
    {
        get
        {
            if (_paused.Count == 0)
            {
                return [];
            }

            var paused = new int[_paused.Count];
            _paused.CopyTo(paused);
            Array.Sort(paused);
            return paused;
        }
    }

    /// <summary>Forgets pause state after assignment changes. Callers must resume Kafka partitions themselves.</summary>
    public void Clear() => _paused.Clear();

    /// <summary>Drops revoked or lost partitions from the paused set without touching the survivors.</summary>
    public void Forget(IEnumerable<int> partitions)
    {
        foreach (var partition in partitions)
        {
            _paused.Remove(partition);
        }
    }

    /// <summary>
    /// Decides which partitions to pause or resume from the latest observed event time per assigned partition.
    /// Returns empty lists until every assigned partition has contributed at least one observation.
    /// </summary>
    public (IReadOnlyList<int> Pause, IReadOnlyList<int> Resume) Decide(
        IReadOnlyDictionary<int, DateTimeOffset> latestByPartition,
        int assignedCount)
    {
        if (!Enabled || assignedCount <= 0 || latestByPartition.Count < assignedCount)
        {
            return ([], []);
        }

        var floor = DateTimeOffset.MaxValue;
        foreach (var when in latestByPartition.Values)
        {
            if (when < floor)
            {
                floor = when;
            }
        }

        List<int>? pause = null;
        List<int>? resume = null;
        foreach (var (partition, when) in latestByPartition)
        {
            var lead = when - floor;
            if (lead > _pauseSkew)
            {
                if (_paused.Add(partition))
                {
                    (pause ??= []).Add(partition);
                }
            }
            else if (lead < _resumeSkew && _paused.Remove(partition))
            {
                (resume ??= []).Add(partition);
            }
        }

        return (pause ?? (IReadOnlyList<int>)[], resume ?? (IReadOnlyList<int>)[]);
    }
}
