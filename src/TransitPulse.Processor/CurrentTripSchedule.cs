using TransitPulse.Domain;

namespace TransitPulse.Processor;

/// <summary>
/// The schedules the loop looks trips up in. A background service builds a new schedule per feed and swaps it in whole,
/// so the loop never waits for the database and never sees a half-built schedule (ADR-0010).
/// </summary>
internal sealed class CurrentTripSchedule
{
    private readonly Dictionary<string, FeedSlot> _feeds;

    /// <summary>One configured feed with its local time zone.</summary>
    /// <param name="feedId">Feed id, e.g. <c>hsl</c>.</param>
    /// <param name="timeZone">The feed's local time zone.</param>
    public CurrentTripSchedule(string feedId, TimeZoneInfo timeZone)
        : this([(feedId, timeZone)])
    {
    }

    /// <summary>Several feeds, each with its own schedule and time zone (stage 4).</summary>
    /// <param name="feeds">Configured feeds; at least one is required, ids must be unique.</param>
    public CurrentTripSchedule(IEnumerable<(string FeedId, TimeZoneInfo TimeZone)> feeds)
    {
        ArgumentNullException.ThrowIfNull(feeds);
        _feeds = new Dictionary<string, FeedSlot>(StringComparer.Ordinal);
        foreach (var (feedId, timeZone) in feeds)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(feedId);
            ArgumentNullException.ThrowIfNull(timeZone);
            if (!_feeds.TryAdd(feedId, new FeedSlot(timeZone)))
            {
                throw new ArgumentException($"Feed '{feedId}' is configured more than once.", nameof(feeds));
            }
        }

        if (_feeds.Count == 0)
        {
            throw new ArgumentException("At least one feed is required.", nameof(feeds));
        }
    }

    /// <summary>Configured feed ids, in insertion order of the dictionary enumerator (ordinal keys).</summary>
    public IReadOnlyCollection<string> FeedIds => _feeds.Keys;

    /// <summary>Local time zone of a configured feed.</summary>
    /// <param name="feedId">Feed id.</param>
    public TimeZoneInfo TimeZoneFor(string feedId) => Slot(feedId).TimeZone;

    /// <summary>Makes a new schedule the current one for a feed; a message already being handled finishes with the old one.</summary>
    /// <param name="feedId">Feed the schedule belongs to.</param>
    /// <param name="schedule">The new schedule.</param>
    public void Replace(string feedId, TripSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        Volatile.Write(ref Slot(feedId).Schedule, schedule);
    }

    /// <summary>Makes a new schedule the current one for the only configured feed (tests and single-feed hosts).</summary>
    /// <param name="schedule">The new schedule.</param>
    public void Replace(TripSchedule schedule)
    {
        if (_feeds.Count != 1)
        {
            throw new InvalidOperationException("Replace(schedule) needs exactly one configured feed; pass the feed id.");
        }

        Replace(_feeds.Keys.First(), schedule);
    }

    /// <summary>Looks up a position's trip.</summary>
    /// <param name="position">The position.</param>
    /// <param name="trip">The scheduled run when the result is <see cref="TripResolution.Found"/>, otherwise <see langword="null"/>.</param>
    /// <returns>The result, or <see langword="null"/> for a feed without a configured schedule.</returns>
    public TripResolution? Resolve(VehiclePosition position, out ScheduledTrip? trip)
    {
        trip = null;
        if (!_feeds.TryGetValue(position.FeedId, out var slot))
        {
            return null;
        }

        if (Volatile.Read(ref slot.Schedule) is not { } schedule)
        {
            return TripResolution.NoSchedule;
        }

        var result = schedule.Find(position.TripId, out trip);
        if (result != TripResolution.Malformed)
        {
            return result;
        }

        // Four slash fields ⇒ intended HSL descriptor (possibly broken). Otherwise treat as a GTFS trip_id (MBTA/Entur).
        if (TripSchedule.LooksLikeHslDescriptor(position.TripId))
        {
            return TripResolution.Malformed;
        }

        var local = TimeZoneInfo.ConvertTime(position.ObservedAt, slot.TimeZone);
        var preferred = DateOnly.FromDateTime(local.DateTime);
        var localSeconds = (local.Hour * 3600) + (local.Minute * 60) + local.Second;
        return schedule.FindByGtfsTripId(position.TripId!, preferred, localSeconds, out trip);
    }

    /// <summary>The current schedule of a feed, or <see langword="null"/> before the first successful load.</summary>
    /// <param name="feedId">Feed id.</param>
    public TripSchedule? ReadCurrent(string feedId) => Volatile.Read(ref Slot(feedId).Schedule);

    /// <summary>The current schedule when exactly one feed is configured.</summary>
    internal TripSchedule? ReadCurrent()
    {
        if (_feeds.Count != 1)
        {
            throw new InvalidOperationException("ReadCurrent() needs exactly one configured feed; pass the feed id.");
        }

        return Volatile.Read(ref _feeds.Values.First().Schedule);
    }

    private FeedSlot Slot(string feedId) =>
        _feeds.TryGetValue(feedId, out var slot)
            ? slot
            : throw new ArgumentException($"Feed '{feedId}' is not configured.", nameof(feedId));

    private sealed class FeedSlot(TimeZoneInfo timeZone)
    {
        public TimeZoneInfo TimeZone { get; } = timeZone;

        // Written by the refresher, read by the loop.
        public TripSchedule? Schedule;
    }
}
