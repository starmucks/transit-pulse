using Npgsql;
using TransitPulse.Infrastructure.Database;
using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Integration.Tests.Postgres;

namespace TransitPulse.Integration.Tests.Alerts;

public sealed class GtfsRouteIdResolverTests(PostgresFixture postgres)
    : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("gtfs-route-resolve-").FullName;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Resolves_exact_route_id_and_unique_short_name()
    {
        var database = await ImportTram9Async();
        var resolver = new GtfsRouteIdResolver(database);

        var byId = await resolver.ResolveAsync("hsl", "1009", Ct);
        Assert.Equal(GtfsRouteIdResolver.ResolveStatus.Resolved, byId.Status);
        Assert.Equal("1009", byId.RouteId);

        var byShort = await resolver.ResolveAsync("hsl", "9", Ct);
        Assert.Equal(GtfsRouteIdResolver.ResolveStatus.Resolved, byShort.Status);
        Assert.Equal("1009", byShort.RouteId);

        var missing = await resolver.ResolveAsync("hsl", "nope", Ct);
        Assert.Equal(GtfsRouteIdResolver.ResolveStatus.NotFound, missing.Status);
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
