using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using TransitPulse.Api.Eta;
using TransitPulse.Infrastructure.Eta;

namespace TransitPulse.Api.Tests;

public sealed class EtaPredictionTests
{
    private static readonly DateTimeOffset _decision = new(2026, 12, 2, 8, 15, 0, TimeSpan.Zero);
    private static readonly Method<ArrivalPredictionRequest, ArrivalPredictionReply> _predict = new(
        MethodType.Unary,
        "transitpulse.eta.v1.ArrivalPrediction",
        "Predict",
        Marshallers.Create((ArrivalPredictionRequest value) => value.ToByteArray(), data => ArrivalPredictionRequest.Parser.ParseFrom(data)),
        Marshallers.Create((ArrivalPredictionReply value) => value.ToByteArray(), data => ArrivalPredictionReply.Parser.ParseFrom(data)));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Grpc_returns_a_versioned_forecast_when_optional_features_are_missing()
    {
        await using var app = await StartAsync(configured: true);
        using var channel = Channel(app);
        var response = await PredictAsync(channel, Request());

        // The synthetic ONNX graph returns the encoded stop sequence as its ETA.
        Assert.Equal("eta-test-v1", response.ModelVersion);
        Assert.Equal(17, response.EtaSeconds);
        Assert.Equal(_decision.AddSeconds(17), response.PredictedArrivalAt.ToDateTimeOffset());
    }

    [Fact]
    public async Task Grpc_identifies_a_missing_required_feature_without_running_the_model()
    {
        await using var app = await StartAsync(configured: true);
        using var channel = Channel(app);
        var request = Request();
        request.Features.Remove("along_route_m");

        var error = await Assert.ThrowsAsync<RpcException>(() => PredictAsync(channel, request));
        Assert.Equal(StatusCode.FailedPrecondition, error.StatusCode);
        Assert.Contains("along_route_m", error.Status.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Grpc_reports_unavailable_when_the_model_is_disabled()
    {
        await using var app = await StartAsync(configured: false);
        using var channel = Channel(app);

        var error = await Assert.ThrowsAsync<RpcException>(() => PredictAsync(channel, Request()));
        Assert.Equal(StatusCode.Unavailable, error.StatusCode);
    }

    [Fact]
    public async Task Grpc_rejects_mismatched_target_and_schema()
    {
        await using var app = await StartAsync(configured: true);
        using var channel = Channel(app);
        var request = Request();
        request.Target.StopSequence++;
        var target = await Assert.ThrowsAsync<RpcException>(() => PredictAsync(channel, request));
        Assert.Equal(StatusCode.InvalidArgument, target.StatusCode);

        request.FeatureSchemaVersion = "another-schema";
        var schema = await Assert.ThrowsAsync<RpcException>(() => PredictAsync(channel, request));
        Assert.Equal(StatusCode.InvalidArgument, schema.StatusCode);
        Assert.Contains("eta-features-v1", schema.Status.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public async Task Grpc_rejects_future_or_nonfinite_observation_age(double age)
    {
        await using var app = await StartAsync(configured: true);
        using var channel = Channel(app);
        var request = Request();
        request.Features["position_age_s"] = age;
        var error = await Assert.ThrowsAsync<RpcException>(() => PredictAsync(channel, request));
        Assert.Equal(StatusCode.InvalidArgument, error.StatusCode);
    }

    private static async Task<WebApplication> StartAsync(bool configured)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<IEtaPredictionStore, PassthroughStore>();
        var bundle = configured ? Path.Combine(AppContext.BaseDirectory, "Fixtures", "Eta") : null;
        EtaPredictionService.AddTo(builder.Services, bundle);
        var app = builder.Build();
        try
        {
            _ = app.Services.GetService<OnnxEtaModel>();
            app.MapGrpcService<EtaPredictionService>();
            await app.StartAsync(Ct);
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    private static GrpcChannel Channel(WebApplication app) =>
        GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = app.GetTestServer().CreateHandler() });

    private static async Task<ArrivalPredictionReply> PredictAsync(GrpcChannel channel, ArrivalPredictionRequest request)
    {
        using var call = channel.CreateCallInvoker().AsyncUnaryCall(_predict, null, new CallOptions(cancellationToken: Ct), request);
        return await call.ResponseAsync;
    }

    private static ArrivalPredictionRequest Request() => new()
    {
        FeatureSchemaVersion = "eta-features-v1",
        DecisionAt = Timestamp.FromDateTimeOffset(_decision),
        Target = new ArrivalTarget
        {
            FeedId = "hsl",
            VehicleId = "vehicle",
            TripId = "trip",
            ServiceDate = "2026-12-02",
            StopId = "stop",
            StopSequence = 17,
        },
        Features =
        {
            // Deliberately differs from schema order.
            ["next_stop_sequence"] = 17,
            ["position_age_s"] = 1,
            ["local_weekday"] = 2,
            ["longitude_deg"] = 24.9,
            ["latitude_deg"] = 60.2,
            ["along_route_m"] = 100,
            ["local_second_of_day"] = 36900,
        },
    };

    private sealed class PassthroughStore : IEtaPredictionStore
    {
        public Task<double> RecordAsync(EtaPredictionRecord prediction, CancellationToken cancellationToken) =>
            Task.FromResult(prediction.ModelEtaSeconds);

        public Task<IReadOnlyList<EtaQuality>> ReadQualityAsync(DateTimeOffset asOf, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<EtaQuality>>([]);
    }
}
