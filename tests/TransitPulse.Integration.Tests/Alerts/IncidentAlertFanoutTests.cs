using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Alerts;
using TransitPulse.Infrastructure.Database;
using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Integration.Tests.Postgres;
using TransitPulse.Worker.Incidents;

namespace TransitPulse.Integration.Tests.Alerts;

/// <summary>Synthetic incident → matching subscription → one outbox row (stage 5.5 / C4 key).</summary>
public sealed class IncidentAlertFanoutTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Matching_subscription_enqueues_one_outbox_row_with_c4_dedup_key()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var subscriptions = new AlertSubscriptionStore(database);
        var outbox = new AlertOutboxStore(database);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        var fanout = new IncidentAlertFanout(
            subscriptions,
            outbox,
            new GtfsStopCoordinateReader(database),
            time,
            NullLogger<IncidentAlertFanout>.Instance);

        await subscriptions.UpsertAsync(
            chatId: "424242",
            feedId: "hsl",
            routeId: "55",
            stopId: null,
            daysOfWeek: [1],
            windowStartUtc: new TimeOnly(7, 0),
            windowEndUtc: new TimeOnly(18, 0),
            delayThresholdSec: 180,
            Ct);

        var incident = new IncidentAlert(
            Id: "hsl/1009+55/20261130T1200Z",
            FeedId: "hsl",
            RouteIds: ["1009", "55"],
            Lon: 24.94,
            Lat: 60.17,
            StartedAt: time.GetUtcNow(),
            MeanDelaySec: 240,
            Title: "Corridor delay",
            Summary: "Mean delay 240 s",
            Status: "unconfirmed");

        Assert.Equal(1, await fanout.EnqueueMatchesAsync(incident, Ct));
        Assert.Equal(0, await fanout.EnqueueMatchesAsync(incident, Ct));

        await using var command = database.CreateCommand(
            "SELECT dedup_key, recipient, status FROM public.alert_outbox");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        Assert.Equal(AlertDedupKey.For(incident.Id, "424242"), reader.GetString(0));
        Assert.Equal("424242", reader.GetString(1));
        Assert.Equal("pending", reader.GetString(2));
        Assert.False(await reader.ReadAsync(Ct));
    }

    [Fact]
    public async Task Non_matching_threshold_enqueues_nothing()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var subscriptions = new AlertSubscriptionStore(database);
        var outbox = new AlertOutboxStore(database);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        var fanout = new IncidentAlertFanout(
            subscriptions,
            outbox,
            new GtfsStopCoordinateReader(database),
            time,
            NullLogger<IncidentAlertFanout>.Instance);

        await subscriptions.UpsertAsync(
            "424242",
            "hsl",
            "55",
            null,
            [1],
            new TimeOnly(7, 0),
            new TimeOnly(18, 0),
            delayThresholdSec: 600,
            Ct);

        var enqueued = await fanout.EnqueueMatchesAsync(
            new IncidentAlert(
                "hsl/55/20261130T1200Z",
                "hsl",
                ["55"],
                24.94,
                60.17,
                time.GetUtcNow(),
                MeanDelaySec: 200,
                "title",
                "summary",
                "unconfirmed"),
            Ct);

        Assert.Equal(0, enqueued);
    }
}
