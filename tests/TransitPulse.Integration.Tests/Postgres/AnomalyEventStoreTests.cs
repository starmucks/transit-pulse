using TransitPulse.Domain;
using TransitPulse.Infrastructure.Anomalies;
using TransitPulse.Infrastructure.Database;

namespace TransitPulse.Integration.Tests.Postgres;

public sealed class AnomalyEventStoreTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static BunchingEvent Episode(DateTimeOffset confirmedAt) => new(
        "hsl",
        "1009",
        0,
        "follower-1",
        "leader-1",
        "trip-f",
        "trip-l",
        new DateOnly(2026, 11, 5),
        new DateOnly(2026, 11, 5),
        new DateTimeOffset(2026, 11, 5, 12, 0, 0, TimeSpan.Zero),
        confirmedAt,
        ActualHeadwaySec: 90,
        ScheduledHeadwaySec: 360);

    [Fact]
    public async Task Upsert_keeps_one_row_when_the_same_event_is_written_twice()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new AnomalyEventStore(database);
        var first = Episode(new DateTimeOffset(2026, 11, 5, 12, 0, 5, TimeSpan.Zero));
        var repeat = Episode(new DateTimeOffset(2026, 11, 5, 12, 0, 6, TimeSpan.Zero));

        await store.UpsertAsync(first, Ct);
        await store.UpsertAsync(repeat, Ct);

        Assert.Equal((1, repeat.ConfirmedAt), await CountAndConfirmedAtAsync(database, first.Id));
    }

    [Fact]
    public async Task Upsert_keeps_one_row_when_confirmed_at_moves_by_a_day_inside_the_window()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new AnomalyEventStore(database);
        var first = Episode(new DateTimeOffset(2026, 11, 5, 12, 0, 0, TimeSpan.Zero));
        var drifted = Episode(new DateTimeOffset(2026, 11, 6, 12, 0, 0, TimeSpan.Zero));

        await store.UpsertAsync(first, Ct);
        await store.UpsertAsync(drifted, Ct);

        Assert.Equal((1, drifted.ConfirmedAt), await CountAndConfirmedAtAsync(database, first.Id));
    }

    [Fact]
    public async Task Concurrent_upserts_for_the_same_id_leave_one_row()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new AnomalyEventStore(database);
        var left = Episode(new DateTimeOffset(2026, 11, 5, 12, 0, 0, TimeSpan.Zero));
        var right = Episode(new DateTimeOffset(2026, 11, 5, 12, 30, 0, TimeSpan.Zero));

        await Task.WhenAll(store.UpsertAsync(left, Ct), store.UpsertAsync(right, Ct));

        await using var command = database.CreateCommand(
            "SELECT count(*)::int FROM public.anomaly_events WHERE id = $1");
        command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = left.Id });
        Assert.Equal(1, await command.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task Migrations_create_anomaly_and_incidents_tables()
    {
        var database = await postgres.CreateDatabaseAsync();
        var applied = await SchemaMigrator.MigrateAsync(database, Ct);

        Assert.Contains("0005_anomaly_and_incidents", applied);
        Assert.True(await TableExistsAsync(database, "public", "anomaly_events"));
        Assert.True(await TableExistsAsync(database, "public", "incidents"));
    }

    private static async Task<(int Count, DateTimeOffset ConfirmedAt)> CountAndConfirmedAtAsync(
        Npgsql.NpgsqlDataSource database, string id)
    {
        await using var command = database.CreateCommand(
            "SELECT count(*), min(confirmed_at), max(confirmed_at) FROM public.anomaly_events WHERE id = $1");
        command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = id });
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        Assert.Equal(reader.GetFieldValue<DateTimeOffset>(1), reader.GetFieldValue<DateTimeOffset>(2));
        return (reader.GetInt32(0), reader.GetFieldValue<DateTimeOffset>(1));
    }

    private static async Task<bool> TableExistsAsync(Npgsql.NpgsqlDataSource database, string schema, string table)
    {
        await using var command = database.CreateCommand(
            """
            SELECT 1 FROM information_schema.tables
            WHERE table_schema = $1 AND table_name = $2
            """);
        command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = schema });
        command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = table });
        return await command.ExecuteScalarAsync(Ct) is not null;
    }
}
