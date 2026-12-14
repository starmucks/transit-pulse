using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using StackExchange.Redis;
using Testcontainers.Redis;
using TransitPulse.Api.Map;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Benchmarks;

internal static class Program
{
    private static int Main(string[] args)
    {
        var summaries = BenchmarkSwitcher.FromTypes([typeof(MapBenchmarks)]).Run(args);
        return summaries.Any(summary => summary.HasCriticalValidationErrors ||
            summary.Reports.Any(report => !report.Success || report.ResultStatistics is null)) ? 1 : 0;
    }
}

/// <summary>Isolates two operations performed once per map subscription per tick.</summary>
[MemoryDiagnoser]
public class MapBenchmarks : IAsyncDisposable
{
    private static readonly GeoBoundingBox _box = new(24.89318, 60.15613, 24.98882, 60.18586);
    private readonly RedisContainer _redis = new RedisBuilder("redis:8.8.3-alpine").Build();
    private ConnectionMultiplexer? _connection;
    private VehicleViewportReader _reader = null!;
    private IReadOnlyList<MapVehicle> _current = null!;
    private Dictionary<string, MapVehicle> _previous = null!;

    /// <summary>Typical central viewport and frame limit.</summary>
    [Params(200, MapViewportLimits.MaxVehiclesPerFrame)]
    public int Vehicles { get; set; }

    /// <summary>Seed the k6 viewport and build independent snapshots with one in five vehicles moving.</summary>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        await _redis.StartAsync();
        _connection = await ConnectionMultiplexer.ConnectAsync(_redis.GetConnectionString());
        _reader = new VehicleViewportReader(_connection);
        var store = new VehicleGeoStore(_connection, TimeSpan.FromHours(1));
        var now = DateTimeOffset.UtcNow;
        var positions = Enumerable.Range(0, Vehicles).Select(i => new EnrichedPosition(
            new VehiclePosition("hsl", $"40/{i}", $"trip-{i}", "1009",
                60.16 + i / 25 * 0.001, 24.90 + i % 25 * 0.003, 5, 90, 12, null, now, now),
            null, 12)).ToArray();
        await store.UpsertManyAsync(positions, CancellationToken.None);

        _current = await ReadViewportAsync();
        _previous = (await ReadViewportAsync())
            .Select((v, i) => i % 5 == 0 ? v with { Lon = v.Lon - 0.0001 } : v)
            .ToDictionary(v => v.VehicleId, StringComparer.Ordinal);
        var delta = Diff();
        if (_current.Count != Vehicles || _previous.Count != Vehicles ||
            delta.Updated.Count != Vehicles / 5 || delta.Added.Count != 0 || delta.Removed.Count != 0)
        {
            throw new InvalidOperationException($"Expected {Vehicles} vehicles, got {_current.Count} and {_previous.Count}, {delta.Updated.Count} updates.");
        }
    }

    /// <summary>Read GEO hits, fetch their attributes and materialize map vehicles.</summary>
    [Benchmark]
    public Task<IReadOnlyList<MapVehicle>> ReadViewportAsync() =>
        _reader.ListInBoxAsync("hsl", _box, null, MapViewportLimits.MaxVehiclesPerFrame, CancellationToken.None);

    /// <summary>Compare two materialized snapshots without Redis I/O.</summary>
    [Benchmark]
    public MapVehicleDelta Diff() => MapDeltaCalculator.Diff(_previous, _current, 1);

    /// <summary>Release the connection and the disposable Redis instance.</summary>
    [GlobalCleanup]
    public async Task CleanupAsync() => await DisposeAsync();

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _connection?.Dispose();
        await _redis.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
