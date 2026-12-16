using TransitPulse.Domain;
using TransitPulse.Infrastructure.Database;
using TransitPulse.Infrastructure.Positions;

namespace TransitPulse.Integration.Tests.Postgres;

public sealed class VehiclePositionStoreTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    // The test database runs the production retention policy.
    private static readonly DateTimeOffset _t0 = DateTimeOffset.UtcNow.AddMinutes(-1);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Insert_writes_one_row_and_ignores_the_same_primary_key()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new VehiclePositionStore(database);
        var first = Enriched("40/415", _t0, 60.17, 24.94);
        var repeat = Enriched("40/415", first.Position.ObservedAt, 60.18, 24.95);

        Assert.Equal(1, await store.InsertManyAsync([first], Ct));
        Assert.Equal(0, await store.InsertManyAsync([repeat], Ct));
        Assert.Equal(1, await CountAsync(database, "hsl", "40/415"));
        Assert.Equal((60.17, 24.94), await CoordinatesAsync(database, "hsl", "40/415", first.Position.ObservedAt));
    }

    [Fact]
    public async Task Insert_keeps_distinct_observed_at_for_the_same_vehicle()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new VehiclePositionStore(database);
        var batch = new[]
        {
            Enriched("40/415", _t0, 60.17, 24.94),
            Enriched("40/415", _t0.AddSeconds(10), 60.171, 24.941),
        };

        Assert.Equal(2, await store.InsertManyAsync(batch, Ct));
        Assert.Equal(2, await CountAsync(database, "hsl", "40/415"));
    }

    [Fact]
    public async Task Insert_keeps_the_first_position_for_duplicate_keys_across_batches()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new VehiclePositionStore(database);
        var first = Enriched("40/415", _t0, 60.17, 24.94);
        var duplicate = Enriched("40/415", _t0, 60.18, 24.95);
        var otherPositions = Enumerable.Range(1, 512)
            .Select(i => Enriched("40/415", _t0.AddSeconds(i), 60.17, 24.94));
        EnrichedPosition[] positions = [first, duplicate, .. otherPositions, duplicate];

        Assert.Equal(513, await store.InsertManyAsync(positions, Ct));
        Assert.Equal(513, await CountAsync(database, "hsl", "40/415"));
        Assert.Equal((60.17, 24.94), await CoordinatesAsync(database, "hsl", "40/415", _t0));
    }

    [Fact]
    public async Task Insert_rolls_back_earlier_batches_when_a_later_batch_is_invalid()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new VehiclePositionStore(database);
        var validPositions = Enumerable.Range(0, 512)
            .Select(i => Enriched("40/415", _t0.AddSeconds(i), 60.17, 24.94));
        EnrichedPosition[] positions = [.. validPositions, null!];

        await Assert.ThrowsAsync<ArgumentNullException>(() => store.InsertManyAsync(positions, Ct));
        Assert.Equal(0, await CountAsync(database, "hsl", "40/415"));
    }

    [Fact]
    public async Task Insert_keeps_nullable_columns_aligned_with_their_vehicle()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new VehiclePositionStore(database);
        var sparse = new EnrichedPosition(
            new VehiclePosition("hsl", "a", null, null, 60.17, 24.94, null, null, null, null, _t0), null, null);
        var full = Enriched("b", _t0, 60.18, 24.95);

        Assert.Equal(2, await store.InsertManyAsync([sparse, full], Ct));
        await using var command = database.CreateCommand(
            """
            SELECT count(*)::int FROM public.vehicle_positions
            WHERE (vehicle_id = 'a' AND ROW(bearing, speed_mps, route_id, trip_id, delay_sec, along_route_m) IS NULL)
               OR (vehicle_id = 'b' AND bearing = 180 AND speed_mps = 8 AND route_id = '1009'
                   AND trip_id = '1009_trip' AND delay_sec = 45 AND along_route_m = 1250.5)
            """);
        Assert.Equal(2, await command.ExecuteScalarAsync(Ct));
    }

    private static EnrichedPosition Enriched(string vehicleId, DateTimeOffset at, double lat, double lon) =>
        new(
            new VehiclePosition(
                "hsl",
                vehicleId,
                "1009_trip",
                "1009",
                lat,
                lon,
                8f,
                180f,
                45,
                null,
                at),
            new ScheduledProgress("1009_trip", "1009", 0, DateOnly.FromDateTime(at.UtcDateTime), 1250.5, null),
            45);

    private static async Task<int> CountAsync(Npgsql.NpgsqlDataSource database, string feedId, string vehicleId)
    {
        await using var command = database.CreateCommand(
            "SELECT count(*)::int FROM public.vehicle_positions WHERE feed_id = $1 AND vehicle_id = $2");
        command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = feedId });
        command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = vehicleId });
        return (int)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<(double Lat, double Lon)> CoordinatesAsync(
        Npgsql.NpgsqlDataSource database, string feedId, string vehicleId, DateTimeOffset at)
    {
        await using var command = database.CreateCommand(
            """
            SELECT lat, lon FROM public.vehicle_positions
            WHERE feed_id = $1 AND vehicle_id = $2 AND observed_at = $3
            """);
        command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = feedId });
        command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = vehicleId });
        command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = at });
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        return (reader.GetDouble(0), reader.GetDouble(1));
    }
}
