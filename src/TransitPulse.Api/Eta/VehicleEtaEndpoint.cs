using System.Globalization;
using Google.Protobuf.WellKnownTypes;
using StackExchange.Redis;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Api.Eta;

internal static class VehicleEtaEndpoint
{
    private const double NeighborRadiusMetres = 1000;
    internal static readonly TimeSpan PositionMaxAge = FeedEtaRules.HelsinkiMaxAge;
    private static readonly TimeSpan _neighborMaxAge = TimeSpan.FromSeconds(120);

    public static void MapVehicleEta(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/v1/feeds/{feedId}/vehicle-eta", ReadAsync)
            .WithName("GetVehicleEta");

    private static async Task<IResult> ReadAsync(
        string feedId, string vehicleId, TimeProvider time, IConnectionMultiplexer redis,
        EtaPredictionService prediction, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!FeedEtaRules.TryGetZone(feedId, out _) || string.IsNullOrWhiteSpace(vehicleId) || !prediction.IsConfigured)
        {
            return TypedResults.NotFound();
        }

        var maxAge = FeedEtaRules.MaxAge(feedId);
        var db = redis.GetDatabase();
        var snapshot = await ReadSnapshotAsync(db, feedId, vehicleId, ct);
        if (snapshot is null || !IsAvailable(snapshot.Position, time.GetUtcNow(), maxAge)
            || snapshot.Schedule is not { NextStop: { IsStanding: false }, AlongRouteMetres: not null })
        {
            return TypedResults.NotFound();
        }

        var position = snapshot.Position;
        var hits = await db.GeoSearchAsync(VehicleGeoStore.GeoKey(feedId), position.Lon, position.Lat,
            new GeoSearchCircle(NeighborRadiusMetres + 5, GeoUnit.Meters)).WaitAsync(ct);
        var neighbors = await Task.WhenAll(hits.Select(hit => (string)hit.Member!)
            .Where(id => id != vehicleId)
            .Select(id => ReadSnapshotAsync(db, feedId, id, ct)));

        var current = await ReadSnapshotAsync(db, feedId, vehicleId, ct);
        if (current is null)
        {
            return TypedResults.NotFound();
        }

        var decision = time.GetUtcNow();
        var request = BuildRequest(current, neighbors.OfType<EnrichedPosition>(), decision);
        if (request is null)
        {
            return TypedResults.NotFound();
        }

        var reply = await prediction.PredictAsync(request, ct);
        var target = request.Target;
        DateTimeOffset? scheduleAndDelay = request.Features.TryGetValue("scheduled_arrival_in_s", out var scheduled)
            && request.Features.TryGetValue("current_delay_s", out var delay) && scheduled + delay >= 0
                ? decision.AddSeconds(scheduled + delay) : null;
        return TypedResults.Ok(new
        {
            target.TripId,
            target.StopId,
            target.StopSequence,
            DecisionAt = decision,
            ValidUntil = current.Position.ObservedAt + maxAge,
            reply.ModelVersion,
            PredictedArrivalAt = reply.PredictedArrivalAt.ToDateTimeOffset(),
            ScheduleAndDelayArrivalAt = scheduleAndDelay,
        });
    }

    internal static ArrivalPredictionRequest? BuildRequest(
        EnrichedPosition snapshot, IEnumerable<EnrichedPosition> neighbors, DateTimeOffset decision)
    {
        var position = snapshot.Position;
        if (!FeedEtaRules.TryGetZone(position.FeedId, out var zone)
            || !IsAvailable(position, decision, FeedEtaRules.MaxAge(position.FeedId))
            || snapshot.Schedule is not { NextStop: { IsStanding: false } stop, AlongRouteMetres: { } along } progress)
        {
            return null;
        }

        var local = TimeZoneInfo.ConvertTime(decision, zone);
        var request = new ArrivalPredictionRequest
        {
            FeatureSchemaVersion = "eta-features-v1",
            DecisionAt = Timestamp.FromDateTimeOffset(decision),
            Target = new ArrivalTarget
            {
                FeedId = position.FeedId,
                VehicleId = position.VehicleId,
                TripId = progress.TripId,
                ServiceDate = progress.ServiceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                StopId = stop.StopId,
                StopSequence = stop.StopSequence,
            },
            Features =
            {
                ["latitude_deg"] = position.Lat,
                ["longitude_deg"] = position.Lon,
                ["position_age_s"] = (decision - position.ObservedAt).TotalSeconds,
                ["along_route_m"] = along,
                ["next_stop_sequence"] = stop.StopSequence,
                ["local_second_of_day"] = (int)local.TimeOfDay.TotalSeconds,
                ["local_weekday"] = ((int)local.DayOfWeek + 6) % 7,
            },
        };
        var nearby = neighbors
            .Where(sample => sample.Schedule is { } route && route.RouteId == progress.RouteId
                && route.DirectionId == progress.DirectionId && sample.Position.FeedId == position.FeedId
                && sample.Position.VehicleId != position.VehicleId
                && IsAvailable(sample.Position, decision, _neighborMaxAge))
            .Select(sample => (sample.Position, Distance: GeoDistance.Metres(position.Lat, position.Lon,
                sample.Position.Lat, sample.Position.Lon)))
            .Where(sample => sample.Distance <= NeighborRadiusMetres)
            .ToArray();
        request.Features["nearby_vehicle_count"] = nearby.Length;
        if (nearby.Length > 0)
        {
            request.Features["nearest_vehicle_distance_m"] = nearby.Min(sample => sample.Distance);
            Add("nearby_speed_mps", Median(nearby.Select(sample => (double?)sample.Position.SpeedMps)));
            Add("nearby_source_delay_s", Median(nearby.Select(sample => (double?)sample.Position.DelaySec)));
        }

        Add("speed_mps", position.SpeedMps);
        Add("heading_deg", position.Bearing);
        Add("occupancy_code", (int?)position.Occupancy);
        Add("current_delay_s", snapshot.DelaySec);
        if (stop.ArrivalSeconds is { } seconds)
        {
            Add("scheduled_arrival_in_s", (ScheduleDeviation.ScheduledAt(progress.ServiceDate, seconds, zone) - decision).TotalSeconds);
        }

        return request;

        void Add(string name, double? value)
        {
            if (value is { } present)
            {
                request.Features[name] = present;
            }
        }
    }

    internal static bool IsAvailable(VehiclePosition position, DateTimeOffset asOf, TimeSpan maxAge) =>
        position.ObservedAt <= asOf && position.ObservedAt >= asOf - maxAge
        && (position.IngestedAt is null || position.IngestedAt <= asOf);

    private static double? Median(IEnumerable<double?> values)
    {
        var sorted = values.OfType<double>().Order().ToArray();
        return sorted.Length == 0 ? null : (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    }

    internal static async Task<EnrichedPosition?> ReadSnapshotAsync(IDatabase db, string feedId, string vehicleId, CancellationToken ct)
    {
        var value = await db.HashGetAsync(VehicleGeoStore.AttributeKey(feedId, vehicleId), VehicleGeoStore.EtaSnapshotField)
            .WaitAsync(ct);
        return value.IsNullOrEmpty ? null : EnrichedPositionMessage.Parse((byte[])value!);
    }
}
