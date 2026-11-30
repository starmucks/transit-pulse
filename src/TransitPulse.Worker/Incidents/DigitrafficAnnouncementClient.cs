using System.Net;
using System.Text.Json;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Digitraffic;

namespace TransitPulse.Worker.Incidents;

/// <summary>Fetches the live Digitraffic traffic-announcement JSON used to confirm Helsinki incidents.</summary>
internal sealed partial class DigitrafficAnnouncementClient : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<DigitrafficAnnouncementClient> _logger;

    /// <summary>Creates the client; it owns the HTTP handler.</summary>
    public DigitrafficAnnouncementClient(ILogger<DigitrafficAnnouncementClient> logger)
    {
        _logger = logger;
        _httpClient = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(15),
        })
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
    }

    /// <summary>Downloads and parses announcements; returns an empty list on failure.</summary>
    /// <param name="url">Absolute Digitraffic URL.</param>
    /// <param name="userHeader"><c>Digitraffic-User</c> value.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task<IReadOnlyList<TrafficAnnouncementRef>> FetchAsync(
        string url,
        string userHeader,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return [];
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrWhiteSpace(userHeader))
        {
            request.Headers.TryAddWithoutValidation("Digitraffic-User", userHeader);
        }

        try
        {
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                LogFetchFailed((int)response.StatusCode, response.ReasonPhrase ?? "");
                return [];
            }

            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            var messages = DigitrafficTrafficMessageReader.Parse(body);
            return messages
                .Select(m => new TrafficAnnouncementRef(m.SituationId, m.Lon, m.Lat, m.ReleaseTime, m.Title))
                .ToList();
        }
        catch (Exception ex) when (
            ex is HttpRequestException or JsonException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            LogFetchError(ex.GetType().Name, ex.Message);
            return [];
        }
    }

    /// <inheritdoc />
    public void Dispose() => _httpClient.Dispose();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Digitraffic fetch failed: HTTP {StatusCode} {Reason}")]
    private partial void LogFetchFailed(int statusCode, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Digitraffic fetch error: {ErrorType}: {Reason}")]
    private partial void LogFetchError(string errorType, string reason);
}
