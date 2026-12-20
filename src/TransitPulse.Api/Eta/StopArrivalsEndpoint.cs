using System.Text.Json;
using Grpc.Core;
using Microsoft.ML.OnnxRuntime;
using Npgsql;
using StackExchange.Redis;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Infrastructure.Redis;
using TransitPulse.Infrastructure.StopEvents;

namespace TransitPulse.Api.Eta;

internal static partial class StopArrivalsEndpoint
{
    private const int BoardLimit = 12;
    private const int StopRadiusMetres = 2000;
    private static readonly TimeSpan _horizon = TimeSpan.FromMinutes(60);

    public static void MapStopArrivals(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/v1/feeds/{feedId}/stops/{stopId}/arrivals", ReadAsync)
            .WithName("GetStopArrivals");

    private static async Task<IResult> ReadAsync(
        string feedId, string stopId, TimeProvider time, IConnectionMultiplexer redis,
        StopScheduleReader schedule, EtaPredictionService prediction, IStopEventReader events,
        ILoggerFactory loggerFactory, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!FeedEtaRules.TryGetZone(feedId, out var zone)
            || await schedule.FindStopAsync(feedId, stopId, ct) is not { } stopPosition)
        {
            return TypedResults.NotFound();
        }

        var (latitude, longitude) = stopPosition;
        var logger = loggerFactory.CreateLogger("TransitPulse.Api.Eta.StopArrivals");
        EnrichedPosition[] live = [];
        var liveUnavailable = false;
        try
        {
            live = await ReadNearbyAsync(redis.GetDatabase(), feedId, latitude, longitude, ct);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException or JsonException)
        {
            ct.ThrowIfCancellationRequested();
            liveUnavailable = true;
            LogLiveUnavailable(logger, stopId, ex);
        }

        var asOf = time.GetUtcNow();
        var scheduled = await schedule.ListAsync(feedId, stopId, zone, asOf, _horizon, BoardLimit * 2, ct);
        var rows = scheduled.ToDictionary(
            item => (item.TripId, item.ServiceDate, item.StopSequence),
            item => new StopArrival(item.TripId, item.ServiceDate, item.StopSequence, item.RouteId, item.RouteLabel,
                VehicleOnTrip(live, item.TripId, item.ServiceDate, item.StopSequence),
                item.ArrivalAt, "schedule", item.ImportedAt, null, null, null));

        var targets = prediction.IsConfigured
            ? SelectTargets(live, stopId, latitude, longitude, asOf, FeedEtaRules.MaxAge(feedId)).ToArray()
            : [];
        HashSet<(string TripId, DateOnly ServiceDate, int StopSequence)> arrived = [];
        if (targets.Length != 0)
        {
            try
            {
                var observed = await events.ListRecentByStopAsync(feedId, stopId, asOf - _horizon, 200, ct);
                arrived = observed.Where(item => item.Kind == "arrival" && item.At <= asOf)
                    .Select(item => (item.TripId, item.ServiceDate, item.StopSequence)).ToHashSet();
            }
            catch (NpgsqlException ex)
            {
                ct.ThrowIfCancellationRequested();
                liveUnavailable = true;
                targets = [];
                LogLiveUnavailable(logger, stopId, ex);
            }
        }

        foreach (var target in targets)
        {
            var progress = target.Schedule!;
            var stop = progress.NextStop!;
            var key = (progress.TripId, progress.ServiceDate, stop.StopSequence);
            if (stop.IsStanding || arrived.Contains(key))
            {
                rows.Remove(key);
                continue;
            }

            var request = VehicleEtaEndpoint.BuildRequest(target, live, asOf);
            if (request is null)
            {
                continue;
            }

            ArrivalPredictionReply reply;
            try
            {
                reply = await prediction.PredictAsync(request, ct);
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException or RpcException or OnnxRuntimeException or InvalidDataException)
            {
                ct.ThrowIfCancellationRequested();
                liveUnavailable = true;
                LogLiveUnavailable(logger, stopId, ex);
                continue;
            }

            var arrivalAt = reply.PredictedArrivalAt.ToDateTimeOffset();
            if (arrivalAt < asOf || arrivalAt >= asOf + _horizon)
            {
                continue;
            }

            var timetable = rows.GetValueOrDefault(key);
            rows[key] = new StopArrival(progress.TripId, progress.ServiceDate, stop.StopSequence, progress.RouteId,
                timetable?.RouteLabel ?? progress.RouteId, target.Position.VehicleId, arrivalAt, "transitPulse", asOf,
                target.Position.ObservedAt + FeedEtaRules.MaxAge(feedId), reply.ModelVersion,
                timetable is null ? null : new ScheduleFallback(timetable.ArrivalAt, timetable.UpdatedAt));
        }

        return TypedResults.Ok(new
        {
            asOf,
            liveUnavailable,
            arrivals = rows.Values.OrderBy(row => row.ArrivalAt)
                .ThenBy(row => row.TripId, StringComparer.Ordinal).ThenBy(row => row.StopSequence).Take(BoardLimit).ToArray(),
        });
    }

    /// <summary>
    /// Live vehicle still heading to this stop on the same trip, if one nearby snapshot matches.
    /// A vehicle whose next stop is already past this sequence has left the call.
    /// </summary>
    internal static string? VehicleOnTrip(
        IEnumerable<EnrichedPosition> live, string tripId, DateOnly serviceDate, int stopSequence) =>
        live.Where(position => position.Schedule is { } progress
                && progress.TripId == tripId
                && progress.ServiceDate == serviceDate
                && progress.NextStop is { } next
                && next.StopSequence <= stopSequence)
            .OrderByDescending(position => position.Schedule!.NextStop!.StopSequence)
            .ThenBy(position => position.Position.VehicleId, StringComparer.Ordinal)
            .Select(position => position.Position.VehicleId)
            .FirstOrDefault();

    internal static IEnumerable<EnrichedPosition> SelectTargets(
        IEnumerable<EnrichedPosition> nearby, string stopId, double latitude, double longitude, DateTimeOffset asOf,
        TimeSpan maxAge) =>
        nearby.Where(position => position.Schedule?.NextStop?.StopId == stopId
                && VehicleEtaEndpoint.IsAvailable(position.Position, asOf, maxAge))
            .Select(position => (Snapshot: position, Distance:
                GeoDistance.Metres(latitude, longitude, position.Position.Lat, position.Position.Lon)))
            .Where(item => item.Distance <= StopRadiusMetres)
            .OrderBy(item => item.Distance)
            .ThenBy(item => item.Snapshot.Position.VehicleId, StringComparer.Ordinal)
            .Select(item => item.Snapshot)
            .DistinctBy(item => (item.Schedule!.TripId, item.Schedule.ServiceDate, item.Schedule.NextStop!.StopSequence))
            .Take(BoardLimit);

    private static async Task<EnrichedPosition[]> ReadNearbyAsync(
        IDatabase db, string feedId, double latitude, double longitude, CancellationToken ct)
    {
        // Include each candidate's 1 km feature neighborhood with room for Redis GEO rounding.
        var hits = await db.GeoSearchAsync(VehicleGeoStore.GeoKey(feedId), longitude, latitude,
            new GeoSearchCircle(StopRadiusMetres + 1005, GeoUnit.Meters)).WaitAsync(ct);
        var snapshots = await Task.WhenAll(hits.Select(hit =>
            VehicleEtaEndpoint.ReadSnapshotAsync(db, feedId, (string)hit.Member!, ct)));
        return snapshots.OfType<EnrichedPosition>().ToArray();
    }

    private sealed record StopArrival(
        string TripId, DateOnly ServiceDate, int StopSequence, string RouteId, string RouteLabel, string? VehicleId,
        DateTimeOffset ArrivalAt, string Source, DateTimeOffset UpdatedAt, DateTimeOffset? ValidUntil, string? ModelVersion,
        ScheduleFallback? ScheduleFallback);

    private sealed record ScheduleFallback(DateTimeOffset ArrivalAt, DateTimeOffset UpdatedAt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Some live forecasts were unavailable at stop {StopId}")]
    private static partial void LogLiveUnavailable(ILogger logger, string stopId, Exception exception);
}
