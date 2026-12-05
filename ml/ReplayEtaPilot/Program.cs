using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Database;
using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Ingestor.Archive;
using TransitPulse.Ingestor.Normalization;
using TransitPulse.Processor;

if (args.Length is < 3 or > 4)
{
    Console.Error.WriteLine("Usage: ReplayEtaPilot <archive-home> <archive-manifest.json> <new-output-directory> [hsl|entur-sky|mbta]");
    return 2;
}

var archiveHome = args[0];
var manifestPath = args[1];
var output = args[2];
var feedId = args.Length == 4 ? args[3] : "hsl";
var (zoneId, feeds) = feedId switch
{
    "hsl" => ("Europe/Helsinki", new[] { "hsl", "hsl-tu", "hsl-stop" }),
    "entur-sky" => ("Europe/Oslo", new[] { "entur-sky-vm" }),
    "mbta" => ("America/New_York", new[] { "mbta-vp" }),
    _ => throw new ArgumentException($"Unsupported replay feed: {feedId}."),
};

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};
var ct = stop.Token;
using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(manifestPath, ct));
var pilot = manifest.RootElement.GetProperty($"{feedId}_pilot");
var from = pilot.GetProperty("read_from").GetDateTimeOffset();
var decisionFrom = pilot.GetProperty("decision_from").GetDateTimeOffset();
var decisionTo = pilot.GetProperty("decision_to_exclusive").GetDateTimeOffset();
var to = pilot.GetProperty("read_to_exclusive").GetDateTimeOffset();
if (!(from < decisionFrom && decisionFrom < decisionTo && decisionTo < to))
{
    throw new InvalidDataException("Expected a decision window with warm-up and trailing observations.");
}

var gtfs = pilot.GetProperty("gtfs");
var snapshotPath = Path.Combine(archiveHome, gtfs.GetProperty("path").GetString()!);
await using (var snapshot = File.OpenRead(snapshotPath))
{
    var actual = Convert.ToHexString(await SHA256.HashDataAsync(snapshot, ct));
    if (!string.Equals(actual, gtfs.GetProperty("sha256").GetString(), StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidDataException("The selected GTFS snapshot does not match the inventory.");
    }
}

var archive = Path.Combine(archiveHome, "archive");
foreach (var feed in feeds)
{
    var expected = pilot.GetProperty("feeds").GetProperty(feed).GetProperty("files").EnumerateArray()
        .Select(file => file.GetProperty("path").GetString()
            ?? throw new InvalidDataException("A manifest file path is null.")).ToHashSet(StringComparer.Ordinal);
    var actual = new HashSet<string>(StringComparer.Ordinal);
    var startHour = DateTimeOffset.FromUnixTimeSeconds((from.ToUnixTimeSeconds() / 3600) * 3600);
    for (var hour = startHour; hour < to; hour = hour.AddHours(1))
    {
        var day = hour.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var pattern = string.Create(CultureInfo.InvariantCulture, $"{feed}-{hour:yyyyMMdd'T'HH'Z'}-*.parquet");
        foreach (var part in Directory.EnumerateFiles(Path.Combine(archive, feed, day), pattern))
        {
            actual.Add(Path.GetRelativePath(archiveHome, part).Replace('\\', '/'));
        }
    }

    if (expected.Count == 0 || !actual.SetEquals(expected))
    {
        throw new InvalidDataException($"Archive parts for {feed} do not match the inventory.");
    }
}

if (Directory.Exists(output))
{
    throw new IOException("Choose a new output directory for each replay.");
}

await using var database = new PostgreSqlBuilder("timescale/timescaledb-ha:pg17.11-ts2.30.2").Build();
await database.StartAsync(ct);
await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
await SchemaMigrator.MigrateAsync(source, ct);
var import = await new GtfsImporter(source).ImportAsync(feedId, snapshotPath, ct);
if (import.Outcome != GtfsImportOutcome.Imported)
{
    throw new InvalidDataException($"Pilot GTFS import failed: {string.Join(", ", import.Report?.Problems ?? [])}");
}

var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
var firstDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(from, zone).Date).AddDays(-1);
var lastDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(to, zone).Date);
var dates = Enumerable.Range(0, lastDate.DayNumber - firstDate.DayNumber + 1).Select(firstDate.AddDays).ToArray();
var loaded = await new TripScheduleReader(source).ReadAsync(feedId, dates, ct)
    ?? throw new InvalidDataException($"No {feedId} schedule was imported.");
var schedule = new CurrentTripSchedule(feedId, zone);
schedule.Replace(loaded.Schedule);

Directory.CreateDirectory(output);
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
using var services = new ServiceCollection().AddLogging().AddPositionRouter().BuildServiceProvider();
var router = services.GetRequiredService<PositionRouter>();
var state = new PartitionState(schedule);
await using var join = feedId == "hsl" ? await PilotJoin.OpenAsync(source, loaded, ct) : null;
var counters = new SortedDictionary<string, long>(StringComparer.Ordinal);
var sampled = new HashSet<(string VehicleId, long Minute)>();
long offset = 0;
var arrivals = new HashSet<(string Id, DateTimeOffset At)>();

await using (var progress = File.CreateText(Path.Combine(output, "progress.jsonl")))
await using (var events = File.CreateText(Path.Combine(output, "arrivals.jsonl")))
await using (var predictions = File.CreateText(Path.Combine(output, "predictions.jsonl")))
await using (var references = File.CreateText(Path.Combine(output, "hfp-arrivals.jsonl")))
{
    await foreach (var raw in ArchiveReader.ReadAsync(archive, feeds, from, to, ct))
    {
        if (raw.FeedId == "hsl-tu")
        {
            if (raw.ReceivedAt < decisionTo)
            {
                foreach (var prediction in await join!.PredictionsAsync(raw, Count, ct))
                {
                    predictions.WriteLine(JsonSerializer.Serialize(prediction, json));
                }
            }

            continue;
        }

        if (raw.FeedId == "hsl-stop")
        {
            if (await join!.ReferenceAsync(raw, Count, ct) is { } reference)
            {
                references.WriteLine(JsonSerializer.Serialize(reference, json));
            }

            continue;
        }

        Count("position_raw");
        foreach (var position in router.Route(raw))
        {
            var result = state.ProcessParsed(offset++, PositionMessage.Key(position), position);
            Count($"processor_{result.Verdict}");
            if (result.Trip is { } resolution)
            {
                Count($"position_trip_{resolution}");
            }

            foreach (var arrival in state.StopEvents)
            {
                if (arrival.Kind == StopEventKind.Arrival && arrival.At >= from && arrival.At < to
                    && arrivals.Add((arrival.Id, arrival.At)))
                {
                    events.WriteLine(JsonSerializer.Serialize(new { arrival, availableAt = raw.ReceivedAt }, json));
                    Count("processor_arrival");
                }
            }

            if (raw.ReceivedAt < decisionFrom || raw.ReceivedAt >= decisionTo ||
                position.ObservedAt > raw.ReceivedAt ||
                result.Position is not { Schedule: { AlongRouteMetres: not null, NextStop: not null } } enriched)
            {
                continue;
            }

            var minute = raw.ReceivedAt.ToUnixTimeSeconds() / 60;
            if (!sampled.Add((position.VehicleId, minute)))
            {
                continue;
            }

            progress.WriteLine(JsonSerializer.Serialize(new { decisionAt = raw.ReceivedAt, enriched }, json));
            Count("progress_sample");
        }
    }
}

await File.WriteAllTextAsync(Path.Combine(output, "replay-summary.json"),
    JsonSerializer.Serialize(new { from, decisionFrom, decisionTo, to, counters, gtfs }, json), ct);
Console.WriteLine($"Replayed {offset:N0} positions and wrote {arrivals.Count:N0} distinct arrival events.");
return 0;

void Count(string key) => counters[key] = counters.GetValueOrDefault(key) + 1;
