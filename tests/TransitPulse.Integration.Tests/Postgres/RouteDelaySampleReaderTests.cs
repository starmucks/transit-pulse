using Npgsql;
using TransitPulse.Infrastructure.Database;
using TransitPulse.Infrastructure.Incidents;

namespace TransitPulse.Integration.Tests.Postgres;

public sealed class RouteDelaySampleReaderTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Theory]
    [InlineData(5, 2, 60.0)]
    [InlineData(30, 3, 70.0)]
    public async Task Baseline_uses_the_tick_hour_and_ends_before_the_detection_window(
        int tickMinute,
        int baselineCount,
        double meanDelaySec)
    {
        var ct = TestContext.Current.CancellationToken;
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, ct);
        // Use a recent UTC hour for the synthetic baseline so the retention job cannot remove it.
        var now = DateTimeOffset.UtcNow;
        var tickHour = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerHour)).AddHours(-1);
        await using var seed = database.CreateCommand(
            """
            INSERT INTO public.vehicle_positions (feed_id, route_id, vehicle_id, observed_at, lon, lat, delay_sec)
            SELECT 'hsl', '1009', 'vehicle', observed_at, 24.94, 60.17, delay_sec
            FROM (VALUES
                ($1::timestamptz - interval '24 hours 5 minutes', 900),
                ($1::timestamptz - interval '23 hours 58 minutes', 40),
                ($1::timestamptz - interval '23 hours 15 minutes', 80),
                ($1::timestamptz + interval '2 minutes', 90),
                ($1::timestamptz + interval '15 minutes', 450),
                ($1::timestamptz + interval '20 minutes', 480)
            ) AS samples(observed_at, delay_sec)
            """);
        seed.Parameters.Add(new NpgsqlParameter { Value = tickHour });
        await seed.ExecuteNonQueryAsync(ct);

        var windowEnd = tickHour.AddMinutes(tickMinute);
        var reader = new RouteDelaySampleReader(database);
        var baselines = await reader.ReadBaselinesAsync(windowEnd.AddMinutes(-15), windowEnd, 14, ct);

        var baseline = Assert.Single(baselines);
        Assert.Equal("1009", baseline.RouteId);
        Assert.Equal(baselineCount, baseline.SampleCount);
        Assert.Equal(meanDelaySec, baseline.MeanDelaySec);
    }
}
