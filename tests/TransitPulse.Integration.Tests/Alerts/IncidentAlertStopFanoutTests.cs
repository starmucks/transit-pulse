using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Alerts;
using TransitPulse.Infrastructure.Database;
using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Integration.Tests.Postgres;
using TransitPulse.Worker.Incidents;

namespace TransitPulse.Integration.Tests.Alerts;

/// <summary>Stop-filtered fanout against a real GTFS snapshot (stage 5.5 review).</summary>
public sealed class IncidentAlertStopFanoutTests(PostgresFixture postgres)
    : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("gtfs-alert-stop-").FullName;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Stop_within_radius_enqueues_far_stop_and_missing_coords_do_not()
    {
        var database = await ImportTram9Async();
        var stops = new GtfsStopCoordinateReader(database);
        var near = await stops.TryGetAsync("hsl", "1020453", Ct);
        Assert.NotNull(near);

        var subscriptions = new AlertSubscriptionStore(database);
        var outbox = new AlertOutboxStore(database);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        var fanout = new IncidentAlertFanout(
            subscriptions,
            outbox,
            stops,
            time,
            NullLogger<IncidentAlertFanout>.Instance);

        await subscriptions.UpsertAsync(
            "1", "hsl", "1009", "1020453", [1], new TimeOnly(7, 0), new TimeOnly(18, 0), 0, Ct);
        await subscriptions.UpsertAsync(
            "2", "hsl", "1009", "no-such-stop", [1], new TimeOnly(7, 0), new TimeOnly(18, 0), 0, Ct);

        var nearIncident = new IncidentAlert(
            "hsl/1009/20261130T1200Z",
            "hsl",
            ["1009"],
            Lon: near!.Value.Lon,
            Lat: near.Value.Lat,
            time.GetUtcNow(),
            300,
            "near",
            "summary",
            "unconfirmed");
        Assert.Equal(1, await fanout.EnqueueMatchesAsync(nearIncident, Ct));

        var farIncident = nearIncident with
        {
            Id = "hsl/1009/20261130T1215Z",
            Lon = near.Value.Lon + 1.0,
            Lat = near.Value.Lat + 1.0,
        };
        Assert.Equal(0, await fanout.EnqueueMatchesAsync(farIncident, Ct));
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private async Task<NpgsqlDataSource> ImportTram9Async()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var zip = GtfsZips.Tram9(Path.Combine(_directory, "snapshot.zip"));
        var result = await new GtfsImporter(database).ImportAsync("hsl", zip, Ct);
        Assert.True(result.Report!.IsValid, string.Join("; ", result.Report.Problems));
        return database;
    }
}
