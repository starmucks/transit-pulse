using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TransitPulse.Api.Eta;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Database;
using TransitPulse.Infrastructure.Eta;
using TransitPulse.Infrastructure.StopEvents;
using TransitPulse.Integration.Tests.Redis;

namespace TransitPulse.Integration.Tests.Postgres;

public sealed class EtaQualityReplayTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    // eta_predictions drops chunks older than 14 days, so a fixed calendar date eventually races retention.
    private static readonly DateTimeOffset _decision = DateTimeOffset.UtcNow.AddMinutes(-10);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Grpc_prediction_retains_baselines_and_matches_the_later_processor_arrival()
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var app = await StartAsync(db, Path.Combine(AppContext.BaseDirectory, "Fixtures", "Eta"));
        using var http = app.GetTestClient();
        using var channel = GrpcChannel.ForAddress(http.BaseAddress!, new GrpcChannelOptions { HttpClient = http });
        var request = Request(_decision, "tram", "trip", "stop", 17);
        request.Features["scheduled_arrival_in_s"] = 50;
        request.Features["current_delay_s"] = 1;
        request.OfficialForecast = new OfficialArrivalForecast
        {
            ReceivedAt = Timestamp.FromDateTimeOffset(_decision.AddSeconds(-5)),
            ArrivalAt = Timestamp.FromDateTimeOffset(_decision.AddSeconds(55)),
        };
        var prediction = await PredictAsync(channel, request);
        Assert.Equal("eta-test-v1", prediction.ModelVersion);
        request.Features["current_delay_s"] = 30;
        Assert.Equal(prediction, await PredictAsync(channel, request));

        request.OfficialForecast.ReceivedAt = Timestamp.FromDateTimeOffset(_decision.AddSeconds(1));
        var invalid = await Assert.ThrowsAsync<RpcException>(() => PredictAsync(channel, request));
        Assert.Equal(StatusCode.InvalidArgument, invalid.StatusCode);

        var stops = new StopEventStore(db);
        var arrival = new VehicleStopEvent("hsl", "tram", "trip", "route", 0, new DateOnly(2026, 12, 2),
            "stop", 17, StopEventKind.Arrival, _decision.AddSeconds(60));
        await stops.UpsertAsync(arrival with { At = _decision.AddSeconds(-1) }, Ct);
        await stops.UpsertAsync(arrival with { Kind = StopEventKind.Departure }, Ct);
        await stops.UpsertAsync(arrival with { StopSequence = 18 }, Ct);
        var before = Assert.Single(await QualityAsync(http, _decision.AddSeconds(61)));
        Assert.Equal(1, before.Predictions);
        Assert.Equal(0, before.Matched);
        Assert.Null(before.ModelMaeSeconds);

        await stops.UpsertAsync(arrival, Ct);
        var quality = Assert.Single(await QualityAsync(http, _decision.AddSeconds(61)));
        Assert.Equal(1, quality.Predictions);
        Assert.Equal(1, quality.Matched);
        Assert.Equal(43, quality.ModelMaeSeconds);
        Assert.Equal(new EtaErrorPair(1, 43, 9), quality.Schedule);
        Assert.Equal(new EtaErrorPair(1, 43, 5), quality.Official);
        Assert.False(quality.Degraded);

        await stops.UpsertAsync(arrival with { At = _decision.AddSeconds(63) }, Ct);
        var corrected = Assert.Single(await QualityAsync(http, _decision.AddSeconds(64)));
        Assert.Equal(1, corrected.Matched);
        Assert.Equal(46, corrected.ModelMaeSeconds);
        Assert.Empty(await QualityAsync(http, _decision.AddHours(2)));
    }

    [Fact]
    public async Task Quality_flags_degradation_only_with_enough_paired_arrivals()
    {
        var db = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(db, Ct);
        var forecasts = new EtaPredictionStore(db);
        var stops = new StopEventStore(db);
        var arrival = new VehicleStopEvent("hsl", "tram", "trip", "route", 0, new DateOnly(2026, 12, 2),
            "stop", 17, StopEventKind.Arrival, _decision.AddSeconds(60));
        for (var index = 0; index < 30; index++)
        {
            var decision = _decision.AddSeconds(index);
            var observed = arrival with { VehicleId = "tram-" + index.ToString(CultureInfo.InvariantCulture) };
            await stops.UpsertAsync(observed, Ct);
            await forecasts.RecordAsync(new EtaPredictionRecord(decision, observed.Id, observed.StopId, observed.FeedId,
                "slow", 1, 60 - index, null, null), Ct);
            if (index == 28)
            {
                var insufficient = Assert.Single(await forecasts.ReadQualityAsync(_decision.AddSeconds(61), Ct));
                Assert.False(insufficient.Degraded);
            }
        }

        var report = Assert.Single(await forecasts.ReadQualityAsync(_decision.AddSeconds(61), Ct));
        Assert.Equal(30, report.Schedule.Samples);
        Assert.Equal(30, report.ScheduleDistinctArrivals);
        Assert.Equal(0, report.Official.Samples);
        Assert.True(report.Degraded);
    }

    [Fact]
    public async Task Archived_Helsinki_replay_compares_the_real_ONNX_model_with_both_baselines()
    {
        var fixture = Environment.GetEnvironmentVariable("ETA_QUALITY_REPLAY_FIXTURE");
        var bundle = Environment.GetEnvironmentVariable("ETA_QUALITY_REPLAY_BUNDLE");
        Assert.SkipWhen(fixture is null || bundle is null, "Set the ETA quality replay fixture and model bundle paths.");
        var cases = File.ReadLines(fixture!).Select(line =>
            JsonSerializer.Deserialize<ArchivedCase>(line, _json) ?? throw new InvalidDataException("Null replay case.")).ToArray();
        Assert.NotEmpty(cases);

        var (db, connectionString) = await postgres.CreateDatabaseWithConnectionAsync();
        var api = Environment.GetEnvironmentVariable("ETA_QUALITY_REPLAY_API");
        await using var app = api is null ? await StartAsync(db, bundle!) : null;
        await using var redis = api is null ? null : new RedisFixture();
        if (redis is not null)
        {
            await redis.InitializeAsync();
        }

        using var process = api is null ? null : StartPublishedApi(api, connectionString, redis!.ConnectionString, bundle!);
        try
        {
            using var http = process is null
                ? app!.GetTestClient()
                : new HttpClient
                {
                    BaseAddress = await ReadListeningAddressAsync(process),
                    DefaultRequestVersion = HttpVersion.Version20,
                    DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact,
                };
            if (process is not null)
            {
                using var health = await http.GetAsync("/health", Ct);
                health.EnsureSuccessStatusCode();
            }

            await VerifyArchivedCasesAsync(db, http, cases);
        }
        finally
        {
            await StopPublishedApiAsync(process);
        }
    }

    private static async Task VerifyArchivedCasesAsync(NpgsqlDataSource db, HttpClient http, ArchivedCase[] cases)
    {
        using var channel = GrpcChannel.ForAddress(http.BaseAddress!, new GrpcChannelOptions { HttpClient = http });
        foreach (var sample in cases)
        {
            var actual = sample.Arrival;
            var request = Request(sample.DecisionAt, actual.VehicleId, actual.TripId, actual.StopId, actual.StopSequence);
            request.Target.ServiceDate = actual.ServiceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            request.Features.Clear();
            foreach (var (name, value) in sample.Features)
            {
                if (value.ValueKind is not JsonValueKind.Null)
                {
                    request.Features.Add(name, value.ValueKind switch
                    {
                        JsonValueKind.True => 1,
                        JsonValueKind.False => 0,
                        _ => value.GetDouble(),
                    });
                }
            }

            if (sample.Official is { } official)
            {
                request.OfficialForecast = new OfficialArrivalForecast
                {
                    ReceivedAt = Timestamp.FromDateTimeOffset(official.ReceivedAt),
                    ArrivalAt = Timestamp.FromDateTimeOffset(DateTimeOffset.FromUnixTimeSeconds(official.ArrivalUnixSeconds)),
                };
            }

            Assert.Equal("eta-lgbm-v1", (await PredictAsync(channel, request)).ModelVersion);
        }

        var cutoff = cases.Max(sample => sample.Arrival.At).AddSeconds(1);
        var before = Assert.Single(await QualityAsync(http, cutoff));
        Assert.Equal(cases.Length, before.Predictions);
        Assert.Equal(0, before.Matched);
        var stops = new StopEventStore(db);
        foreach (var sample in cases.OrderBy(sample => sample.Arrival.At))
        {
            await stops.UpsertAsync(sample.Arrival with { Kind = StopEventKind.Arrival }, Ct);
        }

        var report = Assert.Single(await QualityAsync(http, cutoff));
        Assert.Equal(cases.Length, report.Matched);
        Assert.NotNull(report.ModelMaeSeconds);
        Assert.NotNull(report.Schedule.BaselineMaeSeconds);
        Assert.NotNull(report.Official.BaselineMaeSeconds);
        if (Environment.GetEnvironmentVariable("ETA_QUALITY_REPLAY_REPORT") is { } path)
        {
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(report, _json), Ct);
        }
    }

    private static Process StartPublishedApi(string api, string postgres, string redis, string bundle)
    {
        var executable = Path.GetFullPath(api);
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
        };
        start.ArgumentList.Add(executable);
        start.Environment["ConnectionStrings__transitpulse"] = postgres;
        start.Environment["ConnectionStrings__redis"] = redis;
        start.Environment["Eta__BundleDirectory"] = Path.GetFullPath(bundle);
        start.Environment["DOTNET_ENVIRONMENT"] = "Production";
        start.Environment["Kestrel__Endpoints__Eta__Url"] = "http://127.0.0.1:0";
        start.Environment["Kestrel__Endpoints__Eta__Protocols"] = "Http2";
        start.Environment["Logging__LogLevel__Microsoft.Hosting.Lifetime"] = "Information";
        return Process.Start(start) ?? throw new InvalidOperationException("Failed to start the published API.");
    }

    private static async Task<Uri> ReadListeningAddressAsync(Process api)
    {
        const string prefix = "Now listening on: ";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        while (await api.StandardOutput.ReadLineAsync(deadline.Token) is { } line)
        {
            var index = line.IndexOf(prefix, StringComparison.Ordinal);
            if (index >= 0)
            {
                return new Uri(line[(index + prefix.Length)..]);
            }
        }

        throw new InvalidOperationException("The published API exited before listening.");
    }

    private static async Task StopPublishedApiAsync(Process? api)
    {
        if (api is { HasExited: false })
        {
            api.Kill(entireProcessTree: true);
            await api.WaitForExitAsync(CancellationToken.None);
        }
    }

    private static async Task<WebApplication> StartAsync(NpgsqlDataSource data, string bundle)
    {
        await SchemaMigrator.MigrateAsync(data, Ct);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(data);
        builder.Services.AddSingleton(TimeProvider.System);
        EtaPredictionService.AddTo(builder.Services, bundle);
        var app = builder.Build();
        try
        {
            _ = app.Services.GetRequiredService<OnnxEtaModel>();
            app.MapGrpcService<EtaPredictionService>();
            app.MapEtaQuality();
            await app.StartAsync(Ct);
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    private static readonly Method<ArrivalPredictionRequest, ArrivalPredictionReply> _predict = new(
        MethodType.Unary, "transitpulse.eta.v1.ArrivalPrediction", "Predict",
        Marshallers.Create((ArrivalPredictionRequest value) => value.ToByteArray(), data => ArrivalPredictionRequest.Parser.ParseFrom(data)),
        Marshallers.Create((ArrivalPredictionReply value) => value.ToByteArray(), data => ArrivalPredictionReply.Parser.ParseFrom(data)));

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private static async Task<ArrivalPredictionReply> PredictAsync(GrpcChannel channel, ArrivalPredictionRequest request)
    {
        using var call = channel.CreateCallInvoker().AsyncUnaryCall(_predict, null, new CallOptions(cancellationToken: Ct), request);
        return await call.ResponseAsync;
    }

    private static async Task<IReadOnlyList<EtaQuality>> QualityAsync(HttpClient client, DateTimeOffset cutoff)
    {
        var timestamp = Uri.EscapeDataString(cutoff.ToString("O", CultureInfo.InvariantCulture));
        var report = await client.GetFromJsonAsync<QualityReport>($"/api/v1/eta/quality?asOf={timestamp}", Ct);
        return report!.Groups;
    }

    private static ArrivalPredictionRequest Request(DateTimeOffset decision, string vehicle, string trip, string stop, int sequence) => new()
    {
        FeatureSchemaVersion = "eta-features-v1",
        DecisionAt = Timestamp.FromDateTimeOffset(decision),
        Target = new ArrivalTarget
        {
            FeedId = "hsl",
            VehicleId = vehicle,
            TripId = trip,
            ServiceDate = "2026-12-02",
            StopId = stop,
            StopSequence = sequence,
        },
        Features =
        {
            ["next_stop_sequence"] = sequence,
            ["position_age_s"] = 1,
            ["local_weekday"] = 2,
            ["longitude_deg"] = 24.9,
            ["latitude_deg"] = 60.2,
            ["along_route_m"] = 100,
            ["local_second_of_day"] = 36900,
        },
    };

    private sealed record QualityReport(IReadOnlyList<EtaQuality> Groups);
    private sealed record ArchivedCase(DateTimeOffset DecisionAt, Dictionary<string, JsonElement> Features,
        VehicleStopEvent Arrival, ArchivedOfficial? Official);
    private sealed record ArchivedOfficial(DateTimeOffset ReceivedAt, long ArrivalUnixSeconds);
}
