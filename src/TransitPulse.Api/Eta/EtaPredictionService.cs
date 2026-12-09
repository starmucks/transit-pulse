using System.Globalization;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Eta;

namespace TransitPulse.Api.Eta;

internal sealed class EtaPredictionService(IEtaPredictionStore store, OnnxEtaModel? model = null) : ArrivalPrediction.ArrivalPredictionBase
{
    public static IServiceCollection AddTo(IServiceCollection services, string? bundleDirectory)
    {
        services.AddGrpc(options => options.MaxReceiveMessageSize = 8 * 1024);
        services.TryAddSingleton<IEtaPredictionStore, EtaPredictionStore>();
        services.TryAddSingleton<EtaPredictionService>();
        if (!string.IsNullOrWhiteSpace(bundleDirectory))
        {
            services.AddSingleton(_ => OnnxEtaModel.Load(bundleDirectory));
        }

        return services;
    }

    internal bool IsConfigured => model?.SchemaVersion == "eta-features-v1";

    public override Task<ArrivalPredictionReply> Predict(ArrivalPredictionRequest request, ServerCallContext context) =>
        PredictAsync(request, context.CancellationToken);

    internal async Task<ArrivalPredictionReply> PredictAsync(ArrivalPredictionRequest request, CancellationToken cancellationToken)
    {
        if (model is null)
        {
            throw Error(StatusCode.Unavailable, "ETA model is not configured.");
        }

        if (!string.Equals(request.FeatureSchemaVersion, model.SchemaVersion, StringComparison.Ordinal))
        {
            throw Error(StatusCode.InvalidArgument, $"Expected feature schema {model.SchemaVersion}.");
        }

        if (request.DecisionAt is null || request.Target is null)
        {
            throw Error(StatusCode.FailedPrecondition, "Decision time and arrival target are required.");
        }

        var target = request.Target;
        if (target.FeedId is not ("hsl" or "entur-sky" or "mbta")
            || string.IsNullOrWhiteSpace(target.VehicleId) || string.IsNullOrWhiteSpace(target.TripId)
            || string.IsNullOrWhiteSpace(target.StopId) || !target.HasStopSequence || target.StopSequence < 0
            || !DateOnly.TryParseExact(target.ServiceDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var serviceDate))
        {
            throw Error(StatusCode.InvalidArgument, "Invalid arrival target.");
        }

        DateTimeOffset decision;
        DateTimeOffset? officialReceived = null;
        double? officialEta = null;
        double[] features;
        try
        {
            decision = request.DecisionAt.ToDateTimeOffset();
            features = model.Encode(request.Features);
            if (request.OfficialForecast is { } official)
            {
                if (official.ReceivedAt is null || official.ArrivalAt is null)
                {
                    throw Error(StatusCode.InvalidArgument, "Official forecast needs receipt and arrival timestamps.");
                }

                officialReceived = official.ReceivedAt.ToDateTimeOffset();
                if (officialReceived > decision)
                {
                    throw Error(StatusCode.InvalidArgument, "Official forecast was received after the decision.");
                }

                officialEta = (official.ArrivalAt.ToDateTimeOffset() - decision).TotalSeconds;
            }
        }
        catch (KeyNotFoundException e)
        {
            throw Error(StatusCode.FailedPrecondition, e.Message);
        }
        catch (ArgumentException e)
        {
            throw Error(StatusCode.InvalidArgument, e.Message);
        }
        catch (InvalidOperationException)
        {
            throw Error(StatusCode.InvalidArgument, "Invalid decision or forecast timestamp.");
        }

        if (!request.Features.TryGetValue("next_stop_sequence", out var sequence) || sequence != target.StopSequence)
        {
            throw Error(StatusCode.InvalidArgument, "Arrival target and next-stop feature disagree.");
        }

        if (request.Features.TryGetValue("position_age_s", out var age) && age < 0)
        {
            throw Error(StatusCode.InvalidArgument, "Position observation is after decision time.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var eta = model.Predict(features, count: 1)[0];
        double? schedule = request.Features.TryGetValue("scheduled_arrival_in_s", out var scheduled)
            && request.Features.TryGetValue("current_delay_s", out var delay) ? scheduled + delay : null;
        if (schedule is { } scheduleEta && !double.IsFinite(scheduleEta))
        {
            throw Error(StatusCode.InvalidArgument, "Invalid schedule baseline.");
        }

        try
        {
            _ = decision.AddSeconds(eta);
            var arrivalId = VehicleStopEvent.EventId(
                target.FeedId, target.VehicleId, target.TripId, serviceDate, target.StopSequence, StopEventKind.Arrival);
            eta = await store.RecordAsync(new EtaPredictionRecord(decision, arrivalId, target.StopId, target.FeedId,
                model.Version, eta, schedule, officialEta, officialReceived), cancellationToken);
            return new ArrivalPredictionReply
            {
                ModelVersion = model.Version,
                EtaSeconds = eta,
                PredictedArrivalAt = Timestamp.FromDateTimeOffset(decision.AddSeconds(eta)),
            };
        }
        catch (ArgumentOutOfRangeException)
        {
            throw Error(StatusCode.InvalidArgument, "Predicted arrival is outside the timestamp range.");
        }
    }

    private static RpcException Error(StatusCode code, string message) => new(new Status(code, message));
}
