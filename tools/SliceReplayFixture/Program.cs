using System.Globalization;
using SliceReplayFixture;
using TransitPulse.Ingestor.Archive;

// Builds an HSL route archive hour + matching GTFS slice.
// Usage:
//   dotnet run --project tools/SliceReplayFixture -- [options] [archiveRoot] [gtfsZip] [outputDir] [routeId...]
// Options:
//   --from <ISO-8601>   window start (default 2026-11-04T06:00:00Z, committed tram-9 fixture)
//   --to   <ISO-8601>   window end (default start + 1 hour)
// Defaults target the author's local full archive on D: and tram route 1009 (line 9).

var positional = new List<string>();
DateTimeOffset? fromArg = null;
DateTimeOffset? toArg = null;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] is "--from" && i + 1 < args.Length)
    {
        fromArg = ParseUtc(args[++i]);
        continue;
    }

    if (args[i] is "--to" && i + 1 < args.Length)
    {
        toArg = ParseUtc(args[++i]);
        continue;
    }

    if (args[i].StartsWith("--", StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"Unknown option '{args[i]}'.");
    }

    positional.Add(args[i]);
}

var archiveRoot = positional.ElementAtOrDefault(0) ?? @"D:\TransitPulse\archive";
var gtfsZip = positional.ElementAtOrDefault(1) ?? @"D:\TransitPulse\gtfs\hsl\2026-11-03T1433Z.zip";
var outputDir = positional.ElementAtOrDefault(2)
    ?? Path.GetFullPath(Path.Combine("tests", "TransitPulse.Replay.Tests", "Fixtures", "hsl-tram-9-hour"));
var routes = positional.Count > 3
    ? positional.Skip(3).ToHashSet(StringComparer.Ordinal)
    : new HashSet<string>(StringComparer.Ordinal) { "1009" };

var from = fromArg ?? new DateTimeOffset(2026, 11, 4, 6, 0, 0, TimeSpan.Zero);
var to = toArg ?? from.AddHours(1);
if (to <= from)
{
    throw new InvalidOperationException($"--to ({to:o}) must be after --from ({from:o}).");
}

Console.WriteLine($"Archive: {archiveRoot}");
Console.WriteLine($"GTFS:    {gtfsZip}");
Console.WriteLine($"Output:  {outputDir}");
Console.WriteLine($"Routes:  {string.Join(", ", routes.Order(StringComparer.Ordinal))}");
Console.WriteLine($"Range:   [{from:o}, {to:o})");

Directory.CreateDirectory(outputDir);
var archiveOut = Path.Combine(outputDir, "archive");
if (Directory.Exists(archiveOut))
{
    Directory.Delete(archiveOut, recursive: true);
}

Directory.CreateDirectory(archiveOut);

var kept = 0L;
var seen = 0L;
await using (var file = await OpenArchiveFileAsync(archiveOut, "hsl", from))
{
    await foreach (var record in ArchiveReader.ReadAsync(archiveRoot, ["hsl"], from, to))
    {
        seen++;
        if (!TopicRoute(record.Topic, out var route) || !routes.Contains(route))
        {
            continue;
        }

        await file.AddAsync(record, CancellationToken.None);
        kept++;
        if (kept % 50_000 == 0)
        {
            Console.WriteLine($"  kept {kept:N0} / seen {seen:N0}");
        }
    }

    await file.CompleteAsync(CancellationToken.None);
    Console.WriteLine($"Archive slice: kept {kept:N0} of {seen:N0} records → {file.Path}");
}

if (kept == 0)
{
    throw new InvalidOperationException("No records matched the route filter; check archive path and route ids.");
}

// Processor loads today ± 1 in the feed time zone; keep those three service days only.
var mid = DateOnly.FromDateTime(from.UtcDateTime);
var serviceDays = new DateOnly[] { mid.AddDays(-1), mid, mid.AddDays(1) };
var gtfsOut = Path.Combine(outputDir, "gtfs");
GtfsSlicer.Slice(gtfsZip, gtfsOut, routes, serviceDays);
Console.WriteLine($"GTFS slice → {gtfsOut}");
Console.WriteLine("Done.");

static DateTimeOffset ParseUtc(string value) =>
    DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

// HFP topic route id is segment 9: /hfp/v2/journey/ongoing/vp/{mode}/{op}/{veh}/{route}/…
static bool TopicRoute(string? topic, out string route)
{
    route = "";
    if (string.IsNullOrEmpty(topic))
    {
        return false;
    }

    var parts = topic.Split('/');
    if (parts.Length <= 9 || string.IsNullOrEmpty(parts[9]))
    {
        return false;
    }

    route = parts[9];
    return true;
}

static async Task<ArchiveFile> OpenArchiveFileAsync(string root, string feedId, DateTimeOffset hour)
{
    var directory = Path.Combine(root, feedId, hour.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    Directory.CreateDirectory(directory);
    var path = Path.Combine(
        directory,
        string.Create(CultureInfo.InvariantCulture, $"{feedId}-{hour:yyyyMMdd'T'HH'Z'}-0.parquet"));
    return await ArchiveFile.CreateAsync(path, rowGroupMaxBytes: 16 * 1024 * 1024, CancellationToken.None);
}
