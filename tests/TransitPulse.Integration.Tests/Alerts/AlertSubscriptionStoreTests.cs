using TransitPulse.Infrastructure.Alerts;
using TransitPulse.Infrastructure.Database;
using TransitPulse.Integration.Tests.Postgres;

namespace TransitPulse.Integration.Tests.Alerts;

public sealed class AlertSubscriptionStoreTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Upsert_conflict_returns_same_id_and_delete_is_chat_scoped()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new AlertSubscriptionStore(database);

        var first = await store.UpsertAsync(
            "111",
            "hsl",
            "1009",
            null,
            [1, 2, 3, 4, 5],
            new TimeOnly(7, 0),
            new TimeOnly(9, 0),
            180,
            Ct);
        var again = await store.UpsertAsync(
            "111",
            "hsl",
            "1009",
            null,
            [1, 2, 3, 4, 5],
            new TimeOnly(7, 0),
            new TimeOnly(9, 0),
            180,
            Ct);
        Assert.Equal(first, again);

        var withNullStop = await store.UpsertAsync(
            "111",
            "hsl",
            "1009",
            null,
            [1, 2, 3, 4, 5],
            new TimeOnly(7, 0),
            new TimeOnly(9, 0),
            180,
            Ct);
        Assert.Equal(first, withNullStop);

        Assert.False(await store.DeleteAsync(first, chatId: "999", Ct));
        Assert.True(await store.DeleteAsync(first, chatId: "111", Ct));
        Assert.Empty(await store.ListByChatAsync("111", Ct));
    }

    [Fact]
    public async Task List_by_feed_returns_only_that_feed()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new AlertSubscriptionStore(database);

        await store.UpsertAsync("1", "hsl", "55", null, [1], new TimeOnly(0, 0), new TimeOnly(23, 59), 0, Ct);
        await store.UpsertAsync("1", "mbta", "Red", null, [1], new TimeOnly(0, 0), new TimeOnly(23, 59), 0, Ct);

        var hsl = await store.ListByFeedAsync("hsl", Ct);
        Assert.All(hsl, row => Assert.Equal("hsl", row.FeedId));
        Assert.Single(hsl);
    }
}
