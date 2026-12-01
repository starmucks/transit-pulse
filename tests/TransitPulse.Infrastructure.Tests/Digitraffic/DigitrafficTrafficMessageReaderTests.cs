using System.Text;
using System.Text.Json;
using TransitPulse.Infrastructure.Digitraffic;

namespace TransitPulse.Infrastructure.Tests.Digitraffic;

public sealed class DigitrafficTrafficMessageReaderTests
{
    private static string FixturePath =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "digitraffic", "traffic-announcements.json");

    [Fact]
    public void Parse_fixture_yields_traffic_announcements_with_ids_and_titles()
    {
        var bytes = File.ReadAllBytes(FixturePath);

        var messages = DigitrafficTrafficMessageReader.Parse(bytes);

        Assert.NotEmpty(messages);
        Assert.All(messages, message =>
        {
            Assert.False(string.IsNullOrWhiteSpace(message.SituationId));
            Assert.Equal("TRAFFIC_ANNOUNCEMENT", message.SituationType);
            Assert.False(string.IsNullOrWhiteSpace(message.Title));
            Assert.NotEqual(default, message.ReleaseTime);
        });
        Assert.Contains(messages, message => message.SituationId.StartsWith("GUID", StringComparison.Ordinal));
    }

    [Fact]
    public void Parse_reads_point_coordinates_when_present()
    {
        var json = """
            {
              "type": "FeatureCollection",
              "features": [
                {
                  "type": "Feature",
                  "geometry": { "type": "Point", "coordinates": [24.94, 60.17] },
                  "properties": {
                    "situationId": "GUID1",
                    "situationType": "TRAFFIC_ANNOUNCEMENT",
                    "trafficAnnouncementType": "PRELIMINARY_ACCIDENT_REPORT",
                    "version": 2,
                    "releaseTime": "2026-11-30T12:00:00.000Z",
                    "announcements": [
                      { "language": "EN", "title": "English title" },
                      { "language": "FI", "title": "Suomenkielinen otsikko" }
                    ]
                  }
                },
                {
                  "type": "Feature",
                  "geometry": null,
                  "properties": {
                    "situationId": "GUID2",
                    "situationType": "TRAFFIC_ANNOUNCEMENT",
                    "version": 1,
                    "releaseTime": "2026-11-30T13:00:00Z",
                    "announcements": [ { "language": "FI", "title": "Ilman pistettä" } ]
                  }
                }
              ]
            }
            """;

        var messages = DigitrafficTrafficMessageReader.Parse(Encoding.UTF8.GetBytes(json));

        Assert.Equal(2, messages.Count);
        Assert.Equal(("GUID1", 24.94, 60.17, "Suomenkielinen otsikko", "PRELIMINARY_ACCIDENT_REPORT", 2),
            (messages[0].SituationId, messages[0].Lon, messages[0].Lat, messages[0].Title,
                messages[0].TrafficAnnouncementType, messages[0].Version));
        Assert.Equal(("GUID2", null, null, "Ilman pistettä"),
            (messages[1].SituationId, messages[1].Lon, messages[1].Lat, messages[1].Title));
    }

    [Fact]
    public void Parse_rejects_non_feature_collection()
    {
        var bytes = Encoding.UTF8.GetBytes("""{ "type": "Feature", "properties": {} }""");

        Assert.Throws<JsonException>(() => DigitrafficTrafficMessageReader.Parse(bytes));
    }

    [Fact]
    public void Parse_averages_linestring_and_multilinestring_vertices()
    {
        var json = """
            {
              "type": "FeatureCollection",
              "features": [
                {
                  "type": "Feature",
                  "geometry": {
                    "type": "LineString",
                    "coordinates": [ [24.0, 60.0], [26.0, 62.0] ]
                  },
                  "properties": {
                    "situationId": "GUID-LINE",
                    "situationType": "TRAFFIC_ANNOUNCEMENT",
                    "releaseTime": "2026-11-30T12:00:00Z",
                    "announcements": [ { "language": "FI", "title": "Line" } ]
                  }
                },
                {
                  "type": "Feature",
                  "geometry": {
                    "type": "MultiLineString",
                    "coordinates": [ [ [22.0, 60.0], [24.0, 60.0] ], [ [24.0, 62.0], [26.0, 62.0] ] ]
                  },
                  "properties": {
                    "situationId": "GUID-MULTI",
                    "situationType": "TRAFFIC_ANNOUNCEMENT",
                    "releaseTime": "2026-11-30T12:00:00Z",
                    "announcements": [ { "language": "FI", "title": "Multi" } ]
                  }
                }
              ]
            }
            """;

        var messages = DigitrafficTrafficMessageReader.Parse(Encoding.UTF8.GetBytes(json));

        Assert.Equal(2, messages.Count);
        Assert.Equal(25.0, messages[0].Lon);
        Assert.Equal(61.0, messages[0].Lat);
        Assert.Equal(24.0, messages[1].Lon);
        Assert.Equal(61.0, messages[1].Lat);
    }

    [Fact]
    public void Parse_fixture_yields_coordinates_for_non_point_geometries()
    {
        var messages = DigitrafficTrafficMessageReader.Parse(File.ReadAllBytes(FixturePath));

        Assert.Contains(messages, message => message.Lon is not null && message.Lat is not null);
        // Fixture mixes Point / LineString / MultiLineString; non-points must not all stay null.
        Assert.True(messages.Count(message => message.Lon is not null) >= 5);
    }
}
