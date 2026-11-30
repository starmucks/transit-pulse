namespace TransitPulse.Infrastructure.StopEvents;

/// <summary>
/// One UTC day of feed-level punctuality rolled up from <c>punctuality_by_route_day</c>
/// (or zeros when the continuous aggregate has no rows for that feed/day).
/// </summary>
/// <param name="Day">UTC calendar day of the bucket.</param>
/// <param name="FeedId">Feed id.</param>
/// <param name="Arrivals">Sum of arrival events across routes that day.</param>
/// <param name="OnTimeArrivals">Sum of on-time arrivals across routes.</param>
/// <param name="AvgArrivalDelaySec">
/// Arrival-weighted mean of per-route averages when any route has delay; otherwise <see langword="null"/>.
/// </param>
/// <param name="OnTimeEarlySec">Inclusive early bound of the on-time window (seconds; negative = early).</param>
/// <param name="OnTimeLateSec">Inclusive late bound of the on-time window (seconds).</param>
public sealed record FeedPunctualityDay(
    DateOnly Day,
    string FeedId,
    long Arrivals,
    long OnTimeArrivals,
    double? AvgArrivalDelaySec,
    int OnTimeEarlySec,
    int OnTimeLateSec);
