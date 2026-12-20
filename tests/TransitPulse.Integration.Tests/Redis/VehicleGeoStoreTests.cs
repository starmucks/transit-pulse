using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StackExchange.Redis;
using TransitPulse.Api.Eta;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Eta;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Integration.Tests.Redis;

public sealed class VehicleGeoStoreTests(RedisFixture redis) : IClassFixture<RedisFixture>, IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ConnectionMultiplexer? _connection;

    public async ValueTask InitializeAsync() =>
        _connection = await ConnectionMultiplexer.ConnectAsync(redis.ConnectionString);

    public ValueTask DisposeAsync()
    {
        _connection?.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Vehicle_card_reads_live_forecast_and_discards_an_arrived_or_stale_snapshot()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 8, 15, 0, TimeSpan.Zero));
        var stop = new EnrichedStop("next-stop", 17, 36960, 36960);
        var position = new EnrichedPosition(
            new VehiclePosition("hsl", "eta-test/1", "trip", "line", 60.17, 24.94, 8, 90, 15, null,
                clock.GetUtcNow().AddSeconds(-1)),
            new ScheduledProgress("trip", "line", 0, new DateOnly(2026, 12, 2), 100, stop), 15);
        var store = new VehicleGeoStore(_connection!, time: clock);
        await store.UpsertManyAsync([position], Ct);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton<IConnectionMultiplexer>(_connection!);
        var records = new PredictionRecorder();
        builder.Services.AddSingleton<IEtaPredictionStore>(records);
        EtaPredictionService.AddTo(builder.Services, Path.Combine(AppContext.BaseDirectory, "Fixtures", "Eta"));
        await using var app = builder.Build();
        app.MapVehicleEta();
        await app.StartAsync(Ct);
        using var http = app.GetTestClient();
        const string url = "/api/v1/feeds/hsl/vehicle-eta?vehicleId=eta-test%2F1";

        using var response = await http.GetAsync(url, Ct);
        response.EnsureSuccessStatusCode();
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var forecast = result.RootElement;
        Assert.Equal("next-stop", forecast.GetProperty("stopId").GetString());
        Assert.Equal("eta-test-v1", forecast.GetProperty("modelVersion").GetString());
        Assert.Equal(clock.GetUtcNow().AddSeconds(17), forecast.GetProperty("predictedArrivalAt").GetDateTimeOffset());
        Assert.Equal(clock.GetUtcNow().AddSeconds(75), forecast.GetProperty("scheduleAndDelayArrivalAt").GetDateTimeOffset());
        Assert.Single(records.Predictions);

        await store.UpsertManyAsync([position with { Schedule = position.Schedule! with { NextStop = stop with { IsStanding = true } } }], Ct);
        using var arrived = await http.GetAsync(url, Ct);
        Assert.Equal(HttpStatusCode.NotFound, arrived.StatusCode);

        await store.UpsertManyAsync([position], Ct);
        clock.Advance(TimeSpan.FromSeconds(31));
        using var stale = await http.GetAsync(url, Ct);
        Assert.Equal(HttpStatusCode.NotFound, stale.StatusCode);
        Assert.Single(records.Predictions);
    }

    [Fact]
    public async Task Upsert_writes_geo_member_and_attribute_hash_with_ttl()
    {
        var store = new VehicleGeoStore(_connection!, TimeSpan.FromSeconds(120));
        var at = new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
        var ingested = at.AddMilliseconds(800);
        var enriched = new EnrichedPosition(
            new VehiclePosition(
                "hsl", "40/415", "1009_trip", "1009", 60.17, 24.94, 8f, 180f, 45, null, at, ingested),
            new ScheduledProgress("1009_trip", "1009", 0, new DateOnly(2026, 11, 23), 100, null),
            45);

        await store.UpsertManyAsync([enriched], Ct);

        var db = _connection!.GetDatabase();
        var position = await db.GeoPositionAsync(VehicleGeoStore.GeoKey("hsl"), "40/415");
        Assert.NotNull(position);
        Assert.Equal(24.94, position.Value.Longitude, precision: 5);
        Assert.Equal(60.17, position.Value.Latitude, precision: 5);

        var hash = await db.HashGetAllAsync(VehicleGeoStore.AttributeKey("hsl", "40/415"));
        Assert.Contains(hash, entry => entry.Name == "route_id" && entry.Value == "1009");
        Assert.Contains(hash, entry => entry.Name == "delay_sec" && entry.Value == "45");
        Assert.Contains(
            hash,
            entry => entry.Name == "ingested_at"
                && entry.Value == ingested.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Contains(hash, entry => entry.Name == "redis_written_at" && !entry.Value.IsNullOrEmpty);
        Assert.Contains(hash, entry => entry.Name == "next_stop_id" && entry.Value == "");
        Assert.Contains(hash, entry => entry.Name == VehicleGeoStore.EtaSnapshotField && !entry.Value.IsNullOrEmpty);
        var ttl = await db.KeyTimeToLiveAsync(VehicleGeoStore.AttributeKey("hsl", "40/415"));
        Assert.NotNull(ttl);
        Assert.True(ttl.Value > TimeSpan.FromSeconds(60));
    }

    [Fact]
    public async Task Upsert_overwrites_the_same_vehicle_member()
    {
        var store = new VehicleGeoStore(_connection!, TimeSpan.FromSeconds(120));
        var t0 = new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
        var first = new EnrichedPosition(
            new VehiclePosition("hsl", "40/415", null, "1009", 60.17, 24.94, null, null, null, null, t0),
            null,
            null);
        var second = new EnrichedPosition(
            new VehiclePosition("hsl", "40/415", null, "1009", 60.18, 24.95, null, null, null, null, t0.AddSeconds(10)),
            null,
            12);

        await store.UpsertManyAsync([first], Ct);
        await store.UpsertManyAsync([second], Ct);

        var db = _connection!.GetDatabase();
        var position = await db.GeoPositionAsync(VehicleGeoStore.GeoKey("hsl"), "40/415");
        Assert.NotNull(position);
        Assert.Equal(24.95, position.Value.Longitude, precision: 5);
        Assert.Equal("12", (string?)await db.HashGetAsync(VehicleGeoStore.AttributeKey("hsl", "40/415"), "delay_sec"));
    }

    [Fact]
    public async Task Upsert_writes_and_clears_the_next_stop_id()
    {
        var store = new VehicleGeoStore(_connection!, TimeSpan.FromSeconds(120));
        var at = new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
        var approaching = new EnrichedPosition(
            new VehiclePosition("hsl", "40/415", "1009_trip", "1009", 60.17, 24.94, 8f, 180f, 45, null, at),
            new ScheduledProgress(
                "1009_trip",
                "1009",
                0,
                new DateOnly(2026, 11, 23),
                100,
                new EnrichedStop("1020453", 4, 43200, 43200)),
            45);
        var key = VehicleGeoStore.AttributeKey("hsl", "40/415");

        await store.UpsertManyAsync([approaching], Ct);
        Assert.Equal("1020453", (string?)await _connection!.GetDatabase().HashGetAsync(key, "next_stop_id"));

        await store.UpsertManyAsync([approaching with { Schedule = approaching.Schedule! with { NextStop = null } }], Ct);
        Assert.Equal("", (string?)await _connection.GetDatabase().HashGetAsync(key, "next_stop_id"));
    }

    [Fact]
    public async Task Vehicle_card_serves_a_polled_city_forecast_from_the_shared_snapshot()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 8, 15, 0, TimeSpan.Zero));
        var stop = new EnrichedStop("next-stop", 17, 36960, 36960);
        var position = new EnrichedPosition(
            new VehiclePosition("mbta", "eta-test/boston", "trip", "line", 42.36, -71.06, 8, 90, 15, null,
                clock.GetUtcNow().AddSeconds(-40)),
            new ScheduledProgress("trip", "line", 0, new DateOnly(2026, 12, 2), 100, stop), 15);
        var store = new VehicleGeoStore(_connection!, time: clock);
        await store.UpsertManyAsync([position], Ct);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton<IConnectionMultiplexer>(_connection!);
        builder.Services.AddSingleton<IEtaPredictionStore>(new PredictionRecorder());
        EtaPredictionService.AddTo(builder.Services, Path.Combine(AppContext.BaseDirectory, "Fixtures", "Eta"));
        await using var app = builder.Build();
        app.MapVehicleEta();
        await app.StartAsync(Ct);
        using var http = app.GetTestClient();

        using var response = await http.GetAsync("/api/v1/feeds/mbta/vehicle-eta?vehicleId=eta-test%2Fboston", Ct);
        response.EnsureSuccessStatusCode();
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var scheduled = ScheduleDeviation.ScheduledAt(new DateOnly(2026, 12, 2), 36960, zone);
        Assert.Equal("next-stop", result.RootElement.GetProperty("stopId").GetString());
        Assert.Equal(scheduled.AddSeconds(15), result.RootElement.GetProperty("scheduleAndDelayArrivalAt").GetDateTimeOffset());
        Assert.Equal(clock.GetUtcNow().AddSeconds(20), result.RootElement.GetProperty("validUntil").GetDateTimeOffset());

        clock.Advance(TimeSpan.FromSeconds(21));
        using var stale = await http.GetAsync("/api/v1/feeds/mbta/vehicle-eta?vehicleId=eta-test%2Fboston", Ct);
        Assert.Equal(HttpStatusCode.NotFound, stale.StatusCode);
    }

    private sealed class PredictionRecorder : IEtaPredictionStore
    {
        public List<EtaPredictionRecord> Predictions { get; } = [];

        public Task<double> RecordAsync(EtaPredictionRecord prediction, CancellationToken cancellationToken)
        {
            Predictions.Add(prediction);
            return Task.FromResult(prediction.ModelEtaSeconds);
        }

        public Task<IReadOnlyList<EtaQuality>> ReadQualityAsync(DateTimeOffset asOf, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
