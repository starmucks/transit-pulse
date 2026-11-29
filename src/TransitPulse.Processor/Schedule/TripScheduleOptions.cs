namespace TransitPulse.Processor.Schedule;

/// <summary>One feed's schedule settings under <c>Schedule:Feeds</c>.</summary>
internal sealed class TripScheduleFeedOptions
{
    /// <summary>Feed id, e.g. <c>hsl</c>, <c>entur-sky</c>, <c>mbta</c>.</summary>
    public string FeedId { get; set; } = "";

    /// <summary>The feed's time zone id, e.g. <c>Europe/Helsinki</c>.</summary>
    public string TimeZone { get; set; } = "";
}

/// <summary>Where the schedule comes from and which days it holds, configuration section <c>Schedule</c>.</summary>
internal sealed class TripScheduleOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Schedule";

    /// <summary>
    /// Single-feed id when <see cref="Feeds"/> is empty (demo compose and older hosts). Ignored when
    /// <see cref="Feeds"/> has entries.
    /// </summary>
    public string FeedId { get; set; } = "hsl";

    /// <summary>Single-feed time zone when <see cref="Feeds"/> is empty.</summary>
    public string TimeZone { get; set; } = "Europe/Helsinki";

    /// <summary>Feeds to load; when empty, <see cref="FeedId"/> / <see cref="TimeZone"/> are used alone.</summary>
    public List<TripScheduleFeedOptions> Feeds { get; set; } = [];

    /// <summary>How often to check for a new day or snapshot, and to retry after a failed read.</summary>
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How long the start waits for the first read before the stream begins without a schedule; the read goes on.
    /// </summary>
    public TimeSpan StartupWait { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// A fixed "today" for replaying an old archive hour, whose positions would otherwise fall outside the service days of
    /// the real today. Unset in normal work. Applied to every configured feed.
    /// </summary>
    public DateOnly? ServiceDate { get; set; }

    /// <summary>Feeds to load: <see cref="Feeds"/> when set, otherwise the legacy single pair.</summary>
    public IReadOnlyList<TripScheduleFeedOptions> ResolvedFeeds()
    {
        if (Feeds.Count > 0)
        {
            return Feeds;
        }

        return [new TripScheduleFeedOptions { FeedId = FeedId, TimeZone = TimeZone }];
    }
}
