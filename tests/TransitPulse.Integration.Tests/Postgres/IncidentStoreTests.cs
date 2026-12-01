using TransitPulse.Infrastructure.Database;
using TransitPulse.Infrastructure.Incidents;

namespace TransitPulse.Integration.Tests.Postgres;

public sealed class IncidentStoreTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly string[] _expectedRouteIds = ["1009", "55"];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Upsert_keeps_one_row_when_the_same_incident_is_written_twice()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new IncidentStore(database);
        var started = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        var first = new IncidentRecord(
            "hsl/1009+55/20261130T1200Z",
            "hsl",
            "unconfirmed",
            24.94,
            60.17,
            started,
            started.AddMinutes(1),
            "Corridor delay",
            "summary",
            DigitrafficMessageId: null,
            MeanDelaySec: 240,
            RouteIds: ["1009", "55"]);
        var repeat = first with
        {
            Status = "confirmed",
            DigitrafficMessageId = "GUID1",
            UpdatedAt = started.AddMinutes(2),
            Title = "Onnettomuus",
        };

        await store.UpsertAsync(first, Ct);
        await store.UpsertAsync(repeat, Ct);

        await using var command = database.CreateCommand(
            """
            SELECT count(*), min(status), min(digitraffic_message_id), min(title),
                   min(mean_delay_sec), min(route_ids)
            FROM public.incidents WHERE id = $1
            """);
        command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = first.Id });
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        Assert.Equal(1, reader.GetInt32(0));
        Assert.Equal("confirmed", reader.GetString(1));
        Assert.Equal("GUID1", reader.GetString(2));
        Assert.Equal("Onnettomuus", reader.GetString(3));
        Assert.Equal(240, reader.GetDouble(4));
        Assert.Equal(_expectedRouteIds, reader.GetFieldValue<string[]>(5));
    }
}
