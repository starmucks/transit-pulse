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
        await using var seed = database.CreateCommand(
            """
            INSERT INTO public.vehicle_positions (feed_id, route_id, vehicle_id, observed_at, lon, lat, delay_sec)
            SELECT 'hsl', '1009', 'vehicle', observed_at, 24.94, 60.17, delay_sec
            FROM (VALUES
                (timestamptz '2026-12-02 07:55:00+00', 900),
                (timestamptz '2026-12-02 08:02:00+00', 40),
                (timestamptz '2026-12-02 08:45:00+00', 80),
                (timestamptz '2026-12-03 08:02:00+00', 90),
                (timestamptz '2026-12-03 08:15:00+00', 450),
                (timestamptz '2026-12-03 08:20:00+00', 480)
            ) AS samples(observed_at, delay_sec)
            """);
        await seed.ExecuteNonQueryAsync(ct);

        var windowEnd = new DateTimeOffset(2026, 12, 3, 8, tickMinute, 0, TimeSpan.Zero);
        var reader = new RouteDelaySampleReader(database);
        var baselines = await reader.ReadBaselinesAsync(windowEnd.AddMinutes(-15), windowEnd, 14, ct);

        var baseline = Assert.Single(baselines);
        Assert.Equal("1009", baseline.RouteId);
        Assert.Equal(baselineCount, baseline.SampleCount);
        Assert.Equal(meanDelaySec, baseline.MeanDelaySec);
    }
}
