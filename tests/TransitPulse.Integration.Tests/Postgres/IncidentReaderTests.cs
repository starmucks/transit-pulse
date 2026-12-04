using TransitPulse.Infrastructure.Database;
using TransitPulse.Infrastructure.Incidents;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Integration.Tests.Postgres;

public sealed class IncidentReaderTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task List_returns_recent_unresolved_incidents_inside_the_box()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new IncidentStore(database);
        var reader = new IncidentReader(database);
        var started = new DateTimeOffset(2026, 12, 3, 16, 0, 0, TimeSpan.Zero);
        var inside = Sample("inside", started, 24.94, 60.17, "unconfirmed");
        var outside = Sample("outside", started, 25.50, 60.17, "confirmed") with { RouteIds = ["11", "12"] };
        var resolved = Sample("resolved", started, 24.95, 60.18, "resolved") with { RouteIds = ["21", "22"] };
        var stale = Sample("stale", started.AddHours(-12), 24.94, 60.17, "unconfirmed") with
        {
            RouteIds = ["31", "32"],
            UpdatedAt = started,
        };

        await store.UpsertAsync(inside, Ct);
        await store.UpsertAsync(outside, Ct);
        await store.UpsertAsync(resolved, Ct);
        await store.UpsertAsync(stale, Ct);

        var rows = await reader.ListActiveAsync(
            "hsl",
            started.AddHours(-6).ToOffset(TimeSpan.FromHours(2)),
            started.AddMinutes(-6),
            new GeoBoundingBox(24.9, 60.1, 25.0, 60.2),
            limit: 20,
            Ct);

        var row = Assert.Single(rows);
        Assert.Equal(inside.Id, row.Id);
        Assert.Equal(["1009", "55"], row.RouteIds);
        Assert.Equal(240, row.MeanDelaySec);
    }

    [Fact]
    public async Task List_without_a_box_keeps_every_recent_unresolved_centroid()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new IncidentStore(database);
        var reader = new IncidentReader(database);
        var started = new DateTimeOffset(2026, 12, 3, 16, 0, 0, TimeSpan.Zero);
        await store.UpsertAsync(Sample("inside", started, 24.94, 60.17, "unconfirmed"), Ct);
        await store.UpsertAsync(Sample("outside", started, 25.50, 60.17, "confirmed") with { RouteIds = ["11", "12"] }, Ct);
        await store.UpsertAsync(Sample("resolved", started, 24.95, 60.18, "resolved") with { RouteIds = ["21", "22"] }, Ct);

        var rows = await reader.ListActiveAsync("hsl", started.AddHours(-6), started.AddMinutes(-6), bbox: null, limit: 20, Ct);

        Assert.Equal(
            ["hsl/1009+55/inside", "hsl/1009+55/outside"],
            rows.Select(row => row.Id).OrderBy(id => id, StringComparer.Ordinal));
    }

    [Fact]
    public async Task List_uses_the_latest_slot_before_filtering_and_omits_expired_updates()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new IncidentStore(database);
        var reader = new IncidentReader(database);
        var now = new DateTimeOffset(2026, 12, 3, 16, 0, 0, TimeSpan.Zero);
        var earlier = Sample("earlier-slot", now.AddMinutes(-30), 24.94, 60.17, "unconfirmed") with
        {
            UpdatedAt = now.AddMinutes(-2),
        };
        var latest = Sample("latest-slot", now.AddMinutes(-15), 25.50, 60.17, "confirmed") with
        {
            UpdatedAt = now.AddMinutes(-1),
        };
        var expired = earlier with { Id = "expired", RouteIds = ["11", "12"], UpdatedAt = now.AddMinutes(-7) };
        var resolved = latest with { Id = "resolved", RouteIds = ["21", "22"], Status = "resolved" };
        var beforeResolution = earlier with { Id = "before-resolution", RouteIds = resolved.RouteIds };
        foreach (var row in new[] { earlier, latest, expired, resolved, beforeResolution })
        {
            await store.UpsertAsync(row, Ct);
        }

        var rows = await reader.ListActiveAsync("hsl", now.AddHours(-6), now.AddMinutes(-6), bbox: null, limit: 20, Ct);
        Assert.Equal(latest.Id, Assert.Single(rows).Id);

        var box = new GeoBoundingBox(24.9, 60.1, 25.0, 60.2);
        Assert.Empty(await reader.ListActiveAsync("hsl", now.AddHours(-6), now.AddMinutes(-6), box, 20, Ct));
    }

    private static IncidentRecord Sample(
        string suffix,
        DateTimeOffset started,
        double lon,
        double lat,
        string status) =>
        new(
            $"hsl/1009+55/{suffix}",
            "hsl",
            status,
            lon,
            lat,
            started,
            started.AddMinutes(1),
            "Corridor delay",
            "summary",
            DigitrafficMessageId: null,
            MeanDelaySec: 240,
            RouteIds: ["1009", "55"]);
}
