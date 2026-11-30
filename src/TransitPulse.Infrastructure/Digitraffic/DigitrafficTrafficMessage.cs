using System.Text.Json;

namespace TransitPulse.Infrastructure.Digitraffic;

/// <summary>One road traffic announcement from Digitraffic (Fintraffic).</summary>
/// <param name="SituationId">Stable id of the situation, e.g. <c>GUID50474279</c>.</param>
/// <param name="SituationType">Announcement class from the API, e.g. <c>TRAFFIC_ANNOUNCEMENT</c>.</param>
/// <param name="TrafficAnnouncementType">Subtype when present (accident report, general, …); otherwise null.</param>
/// <param name="Lon">WGS84 longitude of the feature geometry when it is a Point; otherwise null.</param>
/// <param name="Lat">WGS84 latitude of the feature geometry when it is a Point; otherwise null.</param>
/// <param name="Title">Title of the first Finnish (or first available) announcement text.</param>
/// <param name="ReleaseTime">When Digitraffic released this version; UTC.</param>
/// <param name="Version">Message version number from Digitraffic.</param>
public sealed record DigitrafficTrafficMessage(
    string SituationId,
    string SituationType,
    string? TrafficAnnouncementType,
    double? Lon,
    double? Lat,
    string? Title,
    DateTimeOffset ReleaseTime,
    int Version);

/// <summary>
/// Reads Digitraffic traffic-message GeoJSON FeatureCollections archived by the Ingestor. The Worker incident
/// detector (stage 5.3) uses this without a separate service.
/// </summary>
public static class DigitrafficTrafficMessageReader
{
    /// <summary>
    /// Parses every feature in a Digitraffic <c>FeatureCollection</c> body. Malformed features are skipped; a body
    /// that is not a FeatureCollection throws.
    /// </summary>
    /// <param name="utf8Json">Raw HTTP response bytes as archived.</param>
    /// <returns>Messages in document order.</returns>
    /// <exception cref="JsonException">The root is not a FeatureCollection or JSON is invalid.</exception>
    public static IReadOnlyList<DigitrafficTrafficMessage> Parse(ReadOnlySpan<byte> utf8Json)
    {
        // JsonDocument needs a ReadOnlyMemory that outlives the parse; the archive payload is already a byte[].
        using var document = JsonDocument.Parse(utf8Json.ToArray(), new JsonDocumentOptions
        {
            AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow,
        });
        var root = document.RootElement;
        if (!root.TryGetProperty("type", out var type)
            || type.ValueKind != JsonValueKind.String
            || !string.Equals(type.GetString(), "FeatureCollection", StringComparison.Ordinal))
        {
            throw new JsonException("Digitraffic traffic-message body must be a GeoJSON FeatureCollection.");
        }

        if (!root.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("FeatureCollection is missing a features array.");
        }

        var messages = new List<DigitrafficTrafficMessage>(features.GetArrayLength());
        foreach (var feature in features.EnumerateArray())
        {
            if (TryReadFeature(feature, out var message))
            {
                messages.Add(message);
            }
        }

        return messages;
    }

    private static bool TryReadFeature(JsonElement feature, out DigitrafficTrafficMessage message)
    {
        message = null!;
        if (!feature.TryGetProperty("properties", out var properties)
            || properties.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (!properties.TryGetProperty("situationId", out var situationIdElement)
            || situationIdElement.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(situationIdElement.GetString()))
        {
            return false;
        }

        if (!properties.TryGetProperty("situationType", out var situationTypeElement)
            || situationTypeElement.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(situationTypeElement.GetString()))
        {
            return false;
        }

        if (!properties.TryGetProperty("releaseTime", out var releaseElement)
            || releaseElement.ValueKind != JsonValueKind.String
            || !DateTimeOffset.TryParse(releaseElement.GetString(), out var releaseTime))
        {
            return false;
        }

        var version = 0;
        if (properties.TryGetProperty("version", out var versionElement)
            && versionElement.TryGetInt32(out var parsedVersion))
        {
            version = parsedVersion;
        }

        string? announcementType = null;
        if (properties.TryGetProperty("trafficAnnouncementType", out var subtype)
            && subtype.ValueKind == JsonValueKind.String)
        {
            announcementType = subtype.GetString();
        }

        ReadPoint(feature, out var lon, out var lat);
        var title = ReadTitle(properties);

        message = new DigitrafficTrafficMessage(
            situationIdElement.GetString()!,
            situationTypeElement.GetString()!,
            announcementType,
            lon,
            lat,
            title,
            releaseTime.ToUniversalTime(),
            version);
        return true;
    }

    private static void ReadPoint(JsonElement feature, out double? lon, out double? lat)
    {
        lon = null;
        lat = null;
        if (!feature.TryGetProperty("geometry", out var geometry)
            || geometry.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (!geometry.TryGetProperty("type", out var geometryType)
            || geometryType.ValueKind != JsonValueKind.String
            || !string.Equals(geometryType.GetString(), "Point", StringComparison.Ordinal))
        {
            return;
        }

        if (!geometry.TryGetProperty("coordinates", out var coordinates)
            || coordinates.ValueKind != JsonValueKind.Array
            || coordinates.GetArrayLength() < 2)
        {
            return;
        }

        if (coordinates[0].TryGetDouble(out var x) && coordinates[1].TryGetDouble(out var y))
        {
            lon = x;
            lat = y;
        }
    }

    private static string? ReadTitle(JsonElement properties)
    {
        if (!properties.TryGetProperty("announcements", out var announcements)
            || announcements.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        string? fallback = null;
        foreach (var announcement in announcements.EnumerateArray())
        {
            if (!announcement.TryGetProperty("title", out var titleElement)
                || titleElement.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(titleElement.GetString()))
            {
                continue;
            }

            var title = titleElement.GetString();
            if (announcement.TryGetProperty("language", out var language)
                && language.ValueKind == JsonValueKind.String
                && string.Equals(language.GetString(), "FI", StringComparison.OrdinalIgnoreCase))
            {
                return title;
            }

            fallback ??= title;
        }

        return fallback;
    }
}
