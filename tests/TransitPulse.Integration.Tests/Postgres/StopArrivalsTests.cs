using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using StackExchange.Redis;
using TransitPulse.Api.Eta;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Database;
using TransitPulse.Infrastructure.Eta;
using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Infrastructure.Redis;
using TransitPulse.Infrastructure.StopEvents;
using TransitPulse.Integration.Tests.Redis;

namespace TransitPulse.Integration.Tests.Postgres;

public sealed class StopArrivalsTests(PostgresFixture postgres, RedisFixture redis) :
    IClassFixture<PostgresFixture>, IClassFixture<RedisFixture>
{
    private const string Trip = "1009_20261030_Ke_2_2535";
    private const string Stop = "1171402";
    private static readonly DateOnly _serviceDate = new(2026, 10, 31);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Board_prefers_the_model_for_the_exact_next_stop_only_after_receipt()
    {
        var db = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(db, Ct);
        var zip = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.zip");
        try
        {
            GtfsZips.Tram9(zip, files => files["calendar_dates.txt"] =
                "service_id,date,exception_type\n1009_20261030_20261101_Ke,20261031,1\n");
            var imported = await new GtfsImporter(db).ImportAsync("hsl", zip, Ct);
            Assert.True(imported.Report!.IsValid, string.Join("; ", imported.Report.Problems));
        }
        finally
        {
            File.Delete(zip);
        }

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 10, 31, 23, 30, 0, TimeSpan.Zero));
        using var connection = await ConnectionMultiplexer.ConnectAsync(redis.ConnectionString);
        var geo = new VehicleGeoStore(connection, time: clock);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton<IConnectionMultiplexer>(connection);
        builder.Services.AddSingleton(db);
        builder.Services.AddSingleton<StopScheduleReader>();
        builder.Services.AddSingleton<IStopEventReader, StopEventReader>();
        var forecasts = new FailingPredictionStore(new EtaPredictionStore(db));
        builder.Services.AddSingleton<IEtaPredictionStore>(forecasts);
        EtaPredictionService.AddTo(builder.Services, Path.Combine(AppContext.BaseDirectory, "Fixtures", "Eta"));
        await using var app = builder.Build();
        app.MapStopArrivals();
        await app.StartAsync(Ct);
        using var http = app.GetTestClient();

        var scheduled = await ReadTripAsync();
        Assert.Equal("schedule", scheduled.GetProperty("source").GetString());
        Assert.Equal(JsonValueKind.Null, scheduled.GetProperty("vehicleId").ValueKind);
        Assert.Equal(clock.GetUtcNow().AddMinutes(5), scheduled.GetProperty("arrivalAt").GetDateTimeOffset());

        await geo.UpsertManyAsync([Position("1171414", 2, clock.GetUtcNow())], Ct);
        var passed = await ReadTripAsync();
        Assert.Equal("schedule", passed.GetProperty("source").GetString());
        Assert.Equal(JsonValueKind.Null, passed.GetProperty("vehicleId").ValueKind);

        await geo.UpsertManyAsync([Position(Stop, 1, clock.GetUtcNow().AddSeconds(2))], Ct);
        var approaching = await ReadTripAsync();
        Assert.Equal("schedule", approaching.GetProperty("source").GetString());
        Assert.Equal("eta-tram", approaching.GetProperty("vehicleId").GetString());

        clock.Advance(TimeSpan.FromSeconds(2));
        var forecast = await ReadTripAsync();
        Assert.Equal("transitPulse", forecast.GetProperty("source").GetString());
        Assert.Equal("eta-tram", forecast.GetProperty("vehicleId").GetString());
        Assert.Equal("9", forecast.GetProperty("routeLabel").GetString());
        Assert.Equal("eta-test-v1", forecast.GetProperty("modelVersion").GetString());
        Assert.Equal(clock.GetUtcNow().AddSeconds(1), forecast.GetProperty("arrivalAt").GetDateTimeOffset());
        Assert.Equal(scheduled.GetProperty("arrivalAt").GetDateTimeOffset(),
            forecast.GetProperty("scheduleFallback").GetProperty("arrivalAt").GetDateTimeOffset());

        forecasts.Fail = true;
        var inferenceFailure = await ReadResponseAsync();
        Assert.True(inferenceFailure.GetProperty("liveUnavailable").GetBoolean());
        Assert.Equal("schedule", Assert.Single(inferenceFailure.GetProperty("arrivals").EnumerateArray(), IsTestOccurrence)
            .GetProperty("source").GetString());
        forecasts.Fail = false;

        var redisDb = connection.GetDatabase();
        var geoKey = VehicleGeoStore.GeoKey("hsl");
        var backup = geoKey + ":test-backup";
        await redisDb.KeyRenameAsync(geoKey, backup);
        try
        {
            await redisDb.StringSetAsync(geoKey, "invalid GEO data");
            var redisFailure = await ReadResponseAsync();
            Assert.True(redisFailure.GetProperty("liveUnavailable").GetBoolean());
            Assert.Equal("schedule", Assert.Single(redisFailure.GetProperty("arrivals").EnumerateArray(), IsTestOccurrence)
                .GetProperty("source").GetString());
        }
        finally
        {
            await redisDb.KeyRenameAsync(backup, geoKey);
        }

        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal("schedule", (await ReadTripAsync()).GetProperty("source").GetString());

        await new StopEventStore(db).UpsertAsync(new VehicleStopEvent("hsl", "eta-tram", Trip, "1009", 1,
            _serviceDate, Stop, 1, StopEventKind.Arrival, clock.GetUtcNow().AddSeconds(-1)), Ct);
        Assert.DoesNotContain(await ReadBoardAsync(), IsTestOccurrence);
        await geo.UpsertManyAsync([Position(Stop, 1, clock.GetUtcNow())], Ct);
        Assert.DoesNotContain(await ReadBoardAsync(), IsTestOccurrence);

        clock.Advance(TimeSpan.FromDays(2));
        Assert.Empty(await ReadBoardAsync());

        EnrichedPosition Position(string stopId, int sequence, DateTimeOffset received) =>
            new(new VehiclePosition("hsl", "eta-tram", Trip, "1009", 60.2076, 24.92, 3, 90, 0, null,
                    clock.GetUtcNow().AddSeconds(-1), received),
                new ScheduledProgress(Trip, "1009", 1, _serviceDate, 10, new EnrichedStop(stopId, sequence, 92100, null)), 0);

        async Task<JsonElement> ReadTripAsync() => Assert.Single(await ReadBoardAsync(), IsTestOccurrence);

        static bool IsTestOccurrence(JsonElement row) =>
            row.GetProperty("tripId").GetString() == Trip && row.GetProperty("stopSequence").GetInt32() == 1;

        async Task<JsonElement[]> ReadBoardAsync() =>
            (await ReadResponseAsync()).GetProperty("arrivals").EnumerateArray().ToArray();

        async Task<JsonElement> ReadResponseAsync()
        {
            var json = await http.GetStringAsync($"/api/v1/feeds/hsl/stops/{Stop}/arrivals", Ct);
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }
    }

    private sealed class FailingPredictionStore(EtaPredictionStore inner) : IEtaPredictionStore
    {
        public bool Fail { get; set; }

        public Task<double> RecordAsync(EtaPredictionRecord prediction, CancellationToken cancellationToken) =>
            Fail ? throw new NpgsqlException("Test failure recording a forecast.") : inner.RecordAsync(prediction, cancellationToken);

        public Task<IReadOnlyList<EtaQuality>> ReadQualityAsync(DateTimeOffset asOf, CancellationToken cancellationToken) =>
            inner.ReadQualityAsync(asOf, cancellationToken);
    }
}
