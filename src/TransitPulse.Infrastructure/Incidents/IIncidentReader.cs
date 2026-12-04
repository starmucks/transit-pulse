using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Infrastructure.Incidents;

/// <summary>Reads corridor incidents written by the Worker detector for the API and map.</summary>
public interface IIncidentReader
{
    /// <summary>
    /// Lists the latest unresolved detector entry per route group for one feed, newest update first.
    /// A bounding box keeps only entries whose latest centroid lies inside it.
    /// </summary>
    /// <param name="feedId">Feed, e.g. <c>hsl</c>.</param>
    /// <param name="startedSince">Inclusive lower bound on <c>started_at</c> (also limits hypertable chunks).</param>
    /// <param name="updatedSince">Inclusive lower bound on <c>updated_at</c> for an active incident.</param>
    /// <param name="bbox">Optional west/south/east/north filter. <see langword="null"/> returns the whole feed.</param>
    /// <param name="limit">Maximum rows.</param>
    /// <param name="cancellationToken">Stops the query.</param>
    Task<IReadOnlyList<IncidentRecord>> ListActiveAsync(
        string feedId,
        DateTimeOffset startedSince,
        DateTimeOffset updatedSince,
        GeoBoundingBox? bbox,
        int limit,
        CancellationToken cancellationToken);
}
