using Npgsql;

namespace TransitPulse.Infrastructure.Gtfs;

/// <summary>
/// Resolves a user-typed route token to a GTFS <c>route_id</c> in the feed's active snapshot (exact id, else unique
/// <c>route_short_name</c>).
/// </summary>
public sealed class GtfsRouteIdResolver(NpgsqlDataSource dataSource)
{
    /// <summary>Outcome of <see cref="ResolveAsync"/>.</summary>
    public enum ResolveStatus
    {
        /// <summary>Resolved to one <c>route_id</c>.</summary>
        Resolved,

        /// <summary>No active snapshot or no matching route.</summary>
        NotFound,

        /// <summary>Several routes share the same short name; caller must use a GTFS id.</summary>
        Ambiguous,
    }

    /// <summary>Result of resolving a route token.</summary>
    /// <param name="Status">Whether a single id was found.</param>
    /// <param name="RouteId">GTFS route id when <see cref="ResolveStatus.Resolved"/>.</param>
    public readonly record struct ResolveResult(ResolveStatus Status, string? RouteId);

    /// <summary>
    /// Maps <paramref name="routeToken"/> to a GTFS route id: exact <c>route_id</c> first, otherwise a unique short name.
    /// </summary>
    public async Task<ResolveResult> ResolveAsync(
        string feedId,
        string routeToken,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(feedId);
        ArgumentException.ThrowIfNullOrWhiteSpace(routeToken);

        await using var byId = dataSource.CreateCommand(
            """
            SELECT r.route_id
            FROM gtfs.snapshot snap
            JOIN gtfs.routes r ON r.snapshot_id = snap.snapshot_id
            WHERE snap.feed_id = $1 AND snap.is_active AND r.route_id = $2
            LIMIT 1
            """);
        byId.Parameters.Add(new NpgsqlParameter { Value = feedId });
        byId.Parameters.Add(new NpgsqlParameter { Value = routeToken });
        if (await byId.ExecuteScalarAsync(cancellationToken) is string exact)
        {
            return new ResolveResult(ResolveStatus.Resolved, exact);
        }

        await using var byShort = dataSource.CreateCommand(
            """
            SELECT r.route_id
            FROM gtfs.snapshot snap
            JOIN gtfs.routes r ON r.snapshot_id = snap.snapshot_id
            WHERE snap.feed_id = $1 AND snap.is_active AND r.short_name = $2
            ORDER BY r.route_id
            """);
        byShort.Parameters.Add(new NpgsqlParameter { Value = feedId });
        byShort.Parameters.Add(new NpgsqlParameter { Value = routeToken });
        await using var reader = await byShort.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return new ResolveResult(ResolveStatus.NotFound, null);
        }

        var first = reader.GetString(0);
        if (await reader.ReadAsync(cancellationToken))
        {
            return new ResolveResult(ResolveStatus.Ambiguous, null);
        }

        return new ResolveResult(ResolveStatus.Resolved, first);
    }
}
