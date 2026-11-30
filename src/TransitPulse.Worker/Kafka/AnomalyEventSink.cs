using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.Options;
using Npgsql;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Anomalies;
using TransitPulse.Infrastructure.Database;
using TransitPulse.Infrastructure.Kafka;

namespace TransitPulse.Worker.Kafka;

/// <summary>
/// Reads <c>events.anomaly</c> and upserts each bunching event into Postgres by its deterministic id. Delivery stays
/// at-least-once: the Kafka offset moves only after the row is written, so a crash repeats the event and the upsert
/// collapses it (ADR-0014).
/// </summary>
internal sealed partial class AnomalyEventSink(
    IOptions<WorkerKafkaOptions> options,
    NpgsqlDataSource dataSource,
    AnomalyEventStore store,
    AnomalyEventSinkMetrics metrics,
    TimeProvider timeProvider,
    ILogger<AnomalyEventSink> logger) : BackgroundService
{
    private static readonly TimeSpan _pollTimeout = TimeSpan.FromMilliseconds(100);

    private readonly WorkerKafkaOptions _options = options.Value;

    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.Factory.StartNew(() => RunAsync(stoppingToken), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

    private async Task RunAsync(CancellationToken stopping)
    {
        var applied = await SchemaMigrator.MigrateAsync(dataSource, stopping);
        LogMigrated(applied.Count == 0 ? "none" : string.Join(", ", applied));

        await KafkaTopicCreator.EnsureAsync(
            _options.BootstrapServers,
            [Topics.EventsAnomaly with { Name = _options.AnomalyEventsTopic }],
            stopping);

        using var consumer = BuildConsumer();
        consumer.Subscribe(_options.AnomalyEventsTopic);

        try
        {
            var nextCommit = timeProvider.GetUtcNow() + _options.CommitInterval;
            var pending = new List<TopicPartitionOffset>();
            while (!stopping.IsCancellationRequested)
            {
                var result = TryConsume(consumer);
                if (result is { IsPartitionEOF: false })
                {
                    RecordLag(result);
                    try
                    {
                        var bunching = AnomalyEventMessage.ParseBunching(result.Message.Value);
                        await store.UpsertAsync(bunching, stopping);
                        metrics.Written();
                    }
                    catch (Exception ex) when (ex is JsonException or ArgumentException)
                    {
                        LogPoison(result.TopicPartitionOffset.ToString(), ex.GetType().Name, ex.Message);
                    }
                    catch (Exception ex)
                    {
                        metrics.Error();
                        LogUpsertFailed(result.TopicPartitionOffset.ToString(), ex.GetType().Name, ex.Message);
                        throw;
                    }

                    pending.Add(new TopicPartitionOffset(result.TopicPartition, result.Offset + 1));
                }

                if (timeProvider.GetUtcNow() >= nextCommit)
                {
                    Commit(consumer, pending);
                    nextCommit = timeProvider.GetUtcNow() + _options.CommitInterval;
                }
            }

            Commit(consumer, pending);
        }
        finally
        {
            consumer.Close();
        }
    }

    private void RecordLag(ConsumeResult<string, byte[]> result)
    {
        if (result.Message.Timestamp.Type == TimestampType.NotAvailable)
        {
            return;
        }

        var stamped = result.Message.Timestamp.UtcDateTime;
        metrics.Lag((timeProvider.GetUtcNow() - stamped).TotalSeconds);
    }

    private ConsumeResult<string, byte[]>? TryConsume(IConsumer<string, byte[]> consumer)
    {
        try
        {
            return consumer.Consume(_pollTimeout);
        }
        catch (ConsumeException ex) when (!ex.Error.IsFatal && ex.InnerException is null)
        {
            LogConsumeError(ex.Error.Code, ex.Error.Reason);
            return null;
        }
    }

    private void Commit(IConsumer<string, byte[]> consumer, List<TopicPartitionOffset> pending)
    {
        if (pending.Count == 0)
        {
            return;
        }

        var offsets = pending
            .GroupBy(offset => offset.TopicPartition)
            .Select(group => group.MaxBy(offset => offset.Offset.Value)!)
            .ToList();
        try
        {
            consumer.Commit(offsets);
            pending.Clear();
        }
        catch (KafkaException ex) when (!ex.Error.IsFatal)
        {
            LogCommitFailed(ex.Error.Code, ex.Error.Reason);
        }
    }

    private IConsumer<string, byte[]> BuildConsumer() => new ConsumerBuilder<string, byte[]>(new ConsumerConfig
    {
        BootstrapServers = _options.BootstrapServers,
        ClientId = "transitpulse-worker-anomaly-events",
        GroupId = _options.AnomalyGroupId,
        EnableAutoCommit = false,
        AutoOffsetReset = Enum.Parse<AutoOffsetReset>(_options.AnomalyAutoOffsetReset, ignoreCase: true),
        EnablePartitionEof = true,
    }).Build();

    [LoggerMessage(Level = LogLevel.Information, Message = "Schema migrations applied: {Applied}")]
    private partial void LogMigrated(string applied);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read from the broker: {Code}: {Reason}")]
    private partial void LogConsumeError(ErrorCode code, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped unreadable anomaly event at {Offset}: {ErrorType}: {Reason}")]
    private partial void LogPoison(string offset, string errorType, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Anomaly upsert failed at {Offset}: {ErrorType}: {Reason}")]
    private partial void LogUpsertFailed(string offset, string errorType, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Commit failed, will retry: {Code}: {Reason}")]
    private partial void LogCommitFailed(ErrorCode code, string reason);
}
