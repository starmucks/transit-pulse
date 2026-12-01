namespace TransitPulse.Worker.Incidents;

/// <summary>Configuration section <c>IncidentDetection</c> for the Worker corridor detector.</summary>
internal sealed class IncidentDetectionOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "IncidentDetection";

    /// <summary>How often the detector runs.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Length of the warm-position window inspected each tick.</summary>
    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>How many days of same-hour history feed the z-score baseline.</summary>
    public int BaselineLookbackDays { get; set; } = 14;

    /// <summary>Minimum mean delay (seconds) before a route can be elevated.</summary>
    public int MinMeanDelaySec { get; set; } = 180;

    /// <summary>Absolute mean delay floor when the baseline is thin.</summary>
    public int AbsoluteDelaySec { get; set; } = 300;

    /// <summary>Minimum z-score against the baseline.</summary>
    public double MinZScore { get; set; } = 2.0;

    /// <summary>Minimum baseline samples before z-score is used.</summary>
    public int MinBaselineSamples { get; set; } = 20;

    /// <summary>Minimum distinct vehicles per route in the window.</summary>
    public int MinObservationsPerRoute { get; set; } = 3;

    /// <summary>Maximum distance between elevated route centroids (km).</summary>
    public double MaxCentroidDistanceKm { get; set; } = 2.0;

    /// <summary>Minimum elevated routes in a cluster.</summary>
    public int MinElevatedRoutes { get; set; } = 2;

    /// <summary>UTC bucket for deterministic incident ids (see <c>CorridorIncidentOptions.IdSlot</c>).</summary>
    public TimeSpan IdSlot { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Maximum Digitraffic announcement distance from the corridor centroid (km).</summary>
    public double DigitrafficMaxDistanceKm { get; set; } = 3.0;

    /// <summary>Maximum age of a Digitraffic announcement used for confirmation.</summary>
    public TimeSpan DigitrafficMaxAge { get; set; } = TimeSpan.FromHours(6);

    /// <summary>
    /// Digitraffic traffic-announcement URL (same filter as the Ingestor archive feed). Empty disables the HTTP fetch;
    /// Helsinki incidents then stay <c>unconfirmed</c>.
    /// </summary>
    public string DigitrafficUrl { get; set; } =
        "https://tie.digitraffic.fi/api/traffic-message/v1/messages?situationType=TRAFFIC_ANNOUNCEMENT&includeAreaGeometry=false";

    /// <summary>Value of the <c>Digitraffic-User</c> request header.</summary>
    public string DigitrafficUser { get; set; } = "TransitPulse/0.5";
}
