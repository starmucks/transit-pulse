using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Npgsql;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Database;
using TransitPulse.Infrastructure.StopEvents;

namespace TransitPulse.Integration.Tests.Postgres;

public sealed class StopEventStoreTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static VehicleStopEvent Arrival(DateTimeOffset at) => new(
        "hsl",
        "40/415",
        "1009_14",
        "1009",
        0,
        new DateOnly(2026, 11, 5),
        "1020453",
        1,
        StopEventKind.Arrival,
        at);

    [Fact]
    public async Task Write_timings_count_only_completed_operations_when_an_insert_fails()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var factory = services.GetRequiredService<IMeterFactory>();
        using var timings = new MetricCollector<double>(factory, StopEventStore.MeterName, "transitpulse.stop_events.write_duration");
        var store = new StopEventStore(database, factory);
        var arrival = Arrival(new DateTimeOffset(2026, 11, 5, 12, 0, 5, TimeSpan.Zero));

        await store.UpsertAsync(arrival, Ct);
        var error = await Assert.ThrowsAsync<PostgresException>(() => store.UpsertAsync(arrival with { DirectionId = 2 }, Ct));

        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal(
            ["open_connection", "begin_transaction", "write_batch", "commit", "upsert",
             "open_connection", "begin_transaction"],
            timings.GetMeasurementSnapshot().Select(m => m.Tags["operation"]));
        Assert.Equal((1, arrival.At), await CountAndAtAsync(database, arrival.Id));
    }

    [Fact]
    public async Task Failed_batch_restores_prior_rows_and_replay_keeps_the_last_occurrence()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new StopEventStore(database);
        var first = Arrival(new DateTimeOffset(2026, 11, 5, 12, 0, 5, TimeSpan.Zero));
        var updated = first with { At = first.At.AddSeconds(1) };
        var other = first with { StopSequence = 2 };
        await store.UpsertAsync(first, Ct);

        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            store.UpsertManyAsync([updated, other with { DirectionId = 2 }], Ct));

        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal((1, first.At), await CountAndAtAsync(database, first.Id));
        await store.UpsertManyAsync([first, other, updated], Ct);
        await store.UpsertManyAsync([first, other, updated], Ct);
        Assert.Equal((1, updated.At), await CountAndAtAsync(database, first.Id));
        Assert.Equal((1, other.At), await CountAndAtAsync(database, other.Id));
    }

    [Fact]
    public async Task Concurrent_batches_with_opposite_input_order_keep_one_row_per_id()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new StopEventStore(database);
        var first = Arrival(new DateTimeOffset(2026, 11, 5, 12, 0, 5, TimeSpan.Zero));
        var other = first with { StopSequence = 2 };

        await Task.WhenAll(
            store.UpsertManyAsync([first, other], Ct),
            store.UpsertManyAsync([other, first], Ct));

        Assert.Equal((1, first.At), await CountAndAtAsync(database, first.Id));
        Assert.Equal((1, other.At), await CountAndAtAsync(database, other.Id));
    }

    [Fact]
    public async Task Upsert_keeps_one_row_when_the_same_event_is_written_twice()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new StopEventStore(database);
        var first = Arrival(new DateTimeOffset(2026, 11, 5, 12, 0, 5, TimeSpan.Zero));
        var repeat = Arrival(new DateTimeOffset(2026, 11, 5, 12, 0, 6, TimeSpan.Zero));

        await store.UpsertAsync(first, Ct);
        await store.UpsertAsync(repeat, Ct);

        Assert.Equal((1, repeat.At), await CountAndAtAsync(database, first.Id));
    }

    [Fact]
    public async Task Upsert_keeps_one_row_when_at_moves_by_a_day_inside_the_window()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new StopEventStore(database);
        var first = Arrival(new DateTimeOffset(2026, 11, 5, 12, 0, 0, TimeSpan.Zero));
        var drifted = Arrival(new DateTimeOffset(2026, 11, 6, 12, 0, 0, TimeSpan.Zero));

        await store.UpsertAsync(first, Ct);
        await store.UpsertAsync(drifted, Ct);

        Assert.Equal((1, drifted.At), await CountAndAtAsync(database, first.Id));
    }

    [Fact]
    public async Task Concurrent_upserts_for_the_same_id_leave_one_row()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new StopEventStore(database);
        var left = Arrival(new DateTimeOffset(2026, 11, 5, 12, 0, 0, TimeSpan.Zero));
        var right = Arrival(new DateTimeOffset(2026, 11, 5, 12, 30, 0, TimeSpan.Zero));

        await Task.WhenAll(store.UpsertAsync(left, Ct), store.UpsertAsync(right, Ct));

        await using var command = database.CreateCommand(
            "SELECT count(*)::int FROM public.stop_events WHERE id = $1");
        command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = left.Id });
        Assert.Equal(1, await command.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task Upsert_persists_delay_sec_for_punctuality()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new StopEventStore(database);
        var arrival = Arrival(new DateTimeOffset(2026, 11, 5, 12, 0, 5, TimeSpan.Zero)) with { DelaySec = 42 };

        await store.UpsertAsync(arrival, Ct);

        await using var command = database.CreateCommand(
            "SELECT delay_sec FROM public.stop_events WHERE id = $1");
        command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = arrival.Id });
        Assert.Equal(42, await command.ExecuteScalarAsync(Ct));
    }

    private static async Task<(int Count, DateTimeOffset At)> CountAndAtAsync(
        Npgsql.NpgsqlDataSource database, string id)
    {
        await using var command = database.CreateCommand(
            "SELECT count(*), min(at), max(at) FROM public.stop_events WHERE id = $1");
        command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = id });
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        Assert.Equal(reader.GetFieldValue<DateTimeOffset>(1), reader.GetFieldValue<DateTimeOffset>(2));
        return (reader.GetInt32(0), reader.GetFieldValue<DateTimeOffset>(1));
    }
}
