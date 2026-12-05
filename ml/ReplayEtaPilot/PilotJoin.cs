using System.Globalization;
using System.Text.Json;
using Npgsql;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Ingestor.Feeds.Hsl;
using TransitPulse.Ingestor.Pipeline;
using TransitRealtime;

internal sealed class PilotJoin(NpgsqlConnection connection, LoadedTripSchedule loaded) : IAsyncDisposable
{
    private readonly Dictionary<string, Call[]> _calls = new(StringComparer.Ordinal);

    public static async Task<PilotJoin> OpenAsync(NpgsqlDataSource source, LoadedTripSchedule loaded, CancellationToken ct)
        => new(await source.OpenConnectionAsync(ct), loaded);

    public ValueTask DisposeAsync() => connection.DisposeAsync();

    public async Task<List<Prediction>> PredictionsAsync(RawRecord raw, Action<string> count, CancellationToken ct)
    {
        var feed = FeedMessage.Parser.ParseFrom(raw.Payload);
        var rows = new List<Prediction>();
        count("prediction_snapshot");
        foreach (var entity in feed.Entity)
        {
            if (entity.IsDeleted || entity.TripUpdate is not { Trip: { } descriptor } update)
            {
                continue;
            }

            count("prediction_trip");
            if (descriptor.ScheduleRelationship != TripDescriptor.Types.ScheduleRelationship.Scheduled)
            {
                count("prediction_trip_non_scheduled");
                continue;
            }

            var sourceTime = Math.Max(feed.Header.Timestamp, update.Timestamp);
            if (sourceTime > (ulong)raw.ReceivedAt.ToUnixTimeSeconds())
            {
                count("prediction_future_source_timestamp");
                continue;
            }

            if (!descriptor.HasDirectionId || descriptor.DirectionId > 1)
            {
                count("prediction_trip_missing_direction");
                continue;
            }

            var key = string.Create(CultureInfo.InvariantCulture,
                $"{descriptor.RouteId}/{descriptor.DirectionId}/{descriptor.StartDate}/{descriptor.StartTime}");
            var resolution = loaded.Schedule.Find(key, out var trip);
            if (trip is null)
            {
                count($"prediction_trip_{resolution}");
                continue;
            }

            if (descriptor.HasTripId && descriptor.TripId.Length > 0 && descriptor.TripId != trip.TripId)
            {
                count("prediction_trip_id_conflict");
                continue;
            }

            count("prediction_trip_joined");
            var calls = await CallsAsync(trip.TripId, ct);
            foreach (var forecast in update.StopTimeUpdate)
            {
                count("prediction_stop");
                if (forecast.ScheduleRelationship != TripUpdate.Types.StopTimeUpdate.Types.ScheduleRelationship.Scheduled
                    || forecast.Arrival is not { HasTime: true } arrival)
                {
                    count("prediction_stop_no_absolute_arrival");
                    continue;
                }

                if (arrival.Time < raw.ReceivedAt.ToUnixTimeSeconds())
                {
                    count("prediction_stop_past_arrival");
                    continue;
                }

                var sequence = forecast.HasStopSequence ? (long?)forecast.StopSequence : null;
                if (FindCall(calls, forecast.StopId, sequence, "prediction", count) is { } call)
                {
                    rows.Add(new Prediction(Identity(trip, call), raw.ReceivedAt, (long)sourceTime, arrival.Time));
                }
            }
        }

        return rows;
    }

    public async Task<Reference?> ReferenceAsync(RawRecord raw, Action<string> count, CancellationToken ct)
    {
        if (raw.Topic?.StartsWith("/hfp/v2/journey/ongoing/arr/", StringComparison.Ordinal) != true)
        {
            return null;
        }

        count("hfp_arrival");
        using var payload = JsonDocument.Parse(raw.Payload);
        if (!payload.RootElement.TryGetProperty("ARR", out var arr) ||
            arr.Deserialize(HfpJsonContext.Default.HfpVehiclePosition) is not { Tst: { } observed } position ||
            position.Jrn == 9999 ||
            HslPositionNormalizer.VehicleId(raw.Topic) is not { } vehicle ||
            !arr.TryGetProperty("stop", out var stopId) ||
            stopId.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
        {
            count("hfp_invalid_arrival");
            return null;
        }

        var descriptor = HslPositionNormalizer.TripId(position, observed);
        var resolution = loaded.Schedule.Find(descriptor, out var trip);
        if (trip is null)
        {
            count($"hfp_trip_{resolution}");
            return null;
        }

        var calls = await CallsAsync(trip.TripId, ct);
        var id = stopId.ValueKind == JsonValueKind.String ? stopId.GetString()! : stopId.GetRawText();
        return FindCall(calls, id, null, "hfp", count) is { } call
            ? new Reference(Identity(trip, call), vehicle, observed, raw.ReceivedAt)
            : null;
    }

    private async Task<Call[]> CallsAsync(string tripId, CancellationToken ct)
    {
        if (_calls.TryGetValue(tripId, out var calls))
        {
            return calls;
        }

        // Use the trip's GTFS calls. Processor stop patterns can share geometry across different trips.
        await using var query = new NpgsqlCommand(
            "SELECT stop_id, stop_sequence FROM gtfs.stop_times WHERE snapshot_id = $1 AND trip_id = $2 ORDER BY stop_sequence",
            connection);
        query.Parameters.Add(new NpgsqlParameter { Value = loaded.SnapshotId });
        query.Parameters.Add(new NpgsqlParameter { Value = tripId });
        await using var rows = await query.ExecuteReaderAsync(ct);
        var result = new List<Call>();
        while (await rows.ReadAsync(ct))
        {
            result.Add(new Call(rows.GetString(0), rows.GetInt32(1)));
        }

        calls = result.ToArray();
        _calls.Add(tripId, calls);
        return calls;
    }

    private static Call? FindCall(Call[] calls, string stopId, long? sequence, string feed, Action<string> count)
    {
        if (stopId.Length == 0 && sequence is null)
        {
            count($"{feed}_stop_unresolved");
            return null;
        }

        Call? found = null;
        foreach (var call in calls)
        {
            if ((stopId.Length > 0 && stopId != call.Id) || (sequence.HasValue && sequence != call.Sequence))
            {
                continue;
            }

            if (found.HasValue)
            {
                count($"{feed}_stop_ambiguous");
                return null;
            }

            found = call;
        }

        count(found.HasValue ? $"{feed}_stop_joined" : $"{feed}_stop_unresolved");
        return found;
    }

    private static StopIdentity Identity(ScheduledTrip trip, Call call) => new(trip.TripId, trip.ServiceDate, call.Id, call.Sequence);

    private readonly record struct Call(string Id, int Sequence);
}

internal sealed record StopIdentity(string TripId, DateOnly ServiceDate, string StopId, int StopSequence);

internal sealed record Prediction(StopIdentity Stop, DateTimeOffset AvailableAt, long PublishedUnixSeconds, long PredictedUnixSeconds);

internal sealed record Reference(StopIdentity Stop, string VehicleId, DateTimeOffset ObservedAt, DateTimeOffset AvailableAt);
