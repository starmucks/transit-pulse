using System.Globalization;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;

namespace TransitPulse.Api.Eta;

internal sealed class EtaPredictionService(OnnxEtaModel? model = null) : ArrivalPrediction.ArrivalPredictionBase
{
    public static IServiceCollection AddTo(IServiceCollection services, string? bundleDirectory)
    {
        services.AddGrpc(options => options.MaxReceiveMessageSize = 8 * 1024);
        if (!string.IsNullOrWhiteSpace(bundleDirectory))
        {
            services.AddSingleton(_ => OnnxEtaModel.Load(bundleDirectory));
        }

        return services;
    }

    public override Task<ArrivalPredictionReply> Predict(ArrivalPredictionRequest request, ServerCallContext context)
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
            || !DateOnly.TryParseExact(target.ServiceDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            throw Error(StatusCode.InvalidArgument, "Invalid arrival target.");
        }

        DateTimeOffset decision;
        double[] features;
        try
        {
            decision = request.DecisionAt.ToDateTimeOffset();
            features = model.Encode(request.Features);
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
            throw Error(StatusCode.InvalidArgument, "Invalid decision timestamp.");
        }

        if (!request.Features.TryGetValue("next_stop_sequence", out var sequence) || sequence != target.StopSequence)
        {
            throw Error(StatusCode.InvalidArgument, "Arrival target and next-stop feature disagree.");
        }

        if (request.Features.TryGetValue("position_age_s", out var age) && age < 0)
        {
            throw Error(StatusCode.InvalidArgument, "Position observation is after decision time.");
        }

        context.CancellationToken.ThrowIfCancellationRequested();
        var eta = model.Predict(features, count: 1)[0];
        try
        {
            return Task.FromResult(new ArrivalPredictionReply
            {
                ModelVersion = model.Version,
                EtaSeconds = eta,
                PredictedArrivalAt = Timestamp.FromDateTimeOffset(decision.AddSeconds(eta)),
            });
        }
        catch (ArgumentOutOfRangeException)
        {
            throw Error(StatusCode.InvalidArgument, "Predicted arrival is outside the timestamp range.");
        }
    }

    private static RpcException Error(StatusCode code, string message) => new(new Status(code, message));
}
