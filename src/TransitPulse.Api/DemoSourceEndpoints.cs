using TransitPulse.Domain;
using TransitPulse.Infrastructure.Demo;

namespace TransitPulse.Api;

/// <summary>Demo Live↔Replay switch surface for Aspire and the on-demand compose stack.</summary>
internal static class DemoSourceEndpoints
{
    /// <summary>
    /// Maps <c>/api/v1/demo/source</c> when <c>Demo:SourceSwitchEnabled</c> is true; otherwise leaves the routes absent
    /// so production APIs do not expose the control plane.
    /// </summary>
    public static void MapDemoSourceEndpoints(this WebApplication app)
    {
        if (!app.Configuration.GetValue("Demo:SourceSwitchEnabled", false))
        {
            return;
        }

        var group = app.MapGroup("/api/v1/demo").WithTags("Demo");
        group.MapGet("/source", GetAsync);
        group.MapPost("/source", PostAsync);
    }

    private static async Task<IResult> GetAsync(DemoSourceStore store, CancellationToken cancellationToken)
    {
        var desired = await store.GetDesiredAsync(cancellationToken);
        var status = await store.GetStatusAsync(cancellationToken);
        return Results.Json(new DemoSourceResponse(
            Mode: desired ?? DemoSourceProtocol.Live,
            Status: status ?? desired ?? DemoSourceProtocol.Live));
    }

    private static async Task<IResult> PostAsync(
        DemoSourceRequest request,
        DemoSourceStore store,
        CancellationToken cancellationToken)
    {
        var mode = request.Mode?.Trim().ToLowerInvariant();
        if (mode is not (DemoSourceProtocol.Live or DemoSourceProtocol.Replay))
        {
            return Results.BadRequest(new { error = "mode must be 'live' or 'replay'." });
        }

        await store.ClearHotMapAsync(cancellationToken);
        await store.RequestAsync(mode, cancellationToken);
        return Results.Json(new DemoSourceResponse(Mode: mode, Status: DemoSourceProtocol.Switching));
    }

    private sealed record DemoSourceRequest(string? Mode);

    private sealed record DemoSourceResponse(string Mode, string Status);
}
