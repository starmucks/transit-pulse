using System.Diagnostics.Metrics;
using System.Text;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Kafka;
using TransitPulse.Processor;
using TransitPulse.Processor.Kafka;

namespace TransitPulse.Integration.Tests.Kafka;

public sealed class PositionConsumerTests(RedpandaFixture redpanda) : IClassFixture<RedpandaFixture>, IDisposable
{
    private static readonly DateTimeOffset _t0 = new(2026, 11, 5, 12, 0, 0, TimeSpan.Zero);

    private readonly ServiceProvider _services = new ServiceCollection().AddMetrics().BuildServiceProvider();

    public void Dispose() => _services.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static VehiclePosition At(string vehicleId, int seconds, double lat = 60.2) =>
        new("hsl", vehicleId, null, "1009", lat, 24.9, 8f, null, null, null, _t0.AddSeconds(seconds));

    private async Task<(string Input, string Output)> CreateTopicsAsync(string name)
    {
        (string input, string output) = ($"{name}-in", $"{name}-out");
        await KafkaTopicCreator.EnsureAsync(
            redpanda.BootstrapServers,
            [new TopicDefinition(input, 3, TimeSpan.FromHours(1)), new TopicDefinition(output, 3, TimeSpan.FromHours(1))],
            Ct);
        return (input, output);
    }

    private PositionConsumer NewConsumer(
        string input,
        string output,
        TimeSpan? commitInterval = null,
        ILogger<PositionConsumer>? logger = null,
        CurrentTripSchedule? schedule = null,
        string? anomaly = null,
        string? deadLetter = null,
        int processingAttempts = 3,
        IProcessorCheckpointStore? checkpoints = null,
        ICommitBarrier? commitBarrier = null) => new(
        Options.Create(new ProcessorKafkaOptions
        {
            BootstrapServers = redpanda.BootstrapServers,
            GroupId = $"{input}-group",
            InputTopic = input,
            OutputTopic = output,
            AnomalyEventsTopic = anomaly ?? $"{output}-anomaly",
            DeadLetterTopic = deadLetter ?? $"{output}-dlq",
            ProcessingAttempts = processingAttempts,
            // Long by default: a test sees the commit it provokes, not one the timer happened to make.
            CommitInterval = commitInterval ?? TimeSpan.FromHours(1),
        }),
        schedule ?? new CurrentTripSchedule("hsl", TimeZoneInfo.Utc),
        checkpoints ?? new MemoryProcessorCheckpointStore(),
        new PositionMessageReader(),
        commitBarrier ?? new PassThroughCommitBarrier(),
        new ProcessorMetrics(_services.GetRequiredService<IMeterFactory>()),
        TimeProvider.System,
        logger ?? NullLogger<PositionConsumer>.Instance);

    private void Publish(string topic, params VehiclePosition[] positions)
    {
        using var producer = NewProducer();
        foreach (var position in positions)
        {
            producer.Produce(topic, new Message<string, byte[]> { Key = PositionMessage.Key(position), Value = PositionMessage.Value(position) });
        }

        producer.Flush(TimeSpan.FromSeconds(10));
    }

    private IProducer<string, byte[]> NewProducer() =>
        new ProducerBuilder<string, byte[]>(new ProducerConfig { BootstrapServers = redpanda.BootstrapServers, Partitioner = Partitioner.Murmur2Random }).Build();

    /// <summary>Reads until <paramref name="count"/> messages arrived, then a little longer to catch any extra one.</summary>
    private List<ConsumeResult<string, byte[]>> ReadOutput(string topic, int count)
    {
        using var reader = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = redpanda.BootstrapServers,
            GroupId = $"reader-{Guid.NewGuid():N}",
            AutoOffsetReset = AutoOffsetReset.Earliest,
        }).Build();
        reader.Subscribe(topic);

        var received = new List<ConsumeResult<string, byte[]>>();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (received.Count < count && DateTime.UtcNow < deadline)
        {
            if (reader.Consume(TimeSpan.FromSeconds(1)) is { } result)
            {
                received.Add(result);
            }
        }

        var quietUntil = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < quietUntil)
        {
            if (reader.Consume(TimeSpan.FromMilliseconds(200)) is { } result)
            {
                received.Add(result);
            }
        }

        reader.Close();
        return received;
    }

    /// <summary>
    /// Offsets the group has committed for the topic's partitions, summed. Uses AdminClient so a poll does not join
    /// the live group (that rebalance flaked CI with "Broker: Not coordinator").
    /// </summary>
    private long CommittedTotal(string input)
    {
        var groupId = $"{input}-group";
        using var admin = new AdminClientBuilder(new AdminClientConfig
        {
            BootstrapServers = redpanda.BootstrapServers,
        }).Build();
        var partitions = Enumerable.Range(0, 3)
            .Select(partition => new TopicPartition(input, new Partition(partition)))
            .ToList();
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var results = admin.ListConsumerGroupOffsetsAsync(
                    [new ConsumerGroupTopicPartitions(groupId, partitions)]).GetAwaiter().GetResult();
                return results
                    .SelectMany(result => result.Partitions)
                    .Where(partition => !partition.Error.IsError && partition.Offset.Value >= 0)
                    .Sum(partition => partition.Offset.Value);
            }
            catch (KafkaException) when (attempt < 9)
            {
                Thread.Sleep(200);
            }
        }
    }

    [Fact]
    public async Task Plausible_positions_are_published_in_order_and_the_rest_are_dropped()
    {
        var (input, output) = await CreateTopicsAsync("flow");
        var dlq = $"{output}-dlq";
        await KafkaTopicCreator.EnsureAsync(
            redpanda.BootstrapServers,
            [new TopicDefinition(dlq, 1, TimeSpan.FromHours(1))],
            Ct);
        var keptAfterJump = At("40/415", 3);
        Publish(input, At("40/415", 0), At("40/415", 1), At("40/415", 2, lat: 61.5), keptAfterJump, At("12/7", 0));
        using (var producer = NewProducer())
        {
            producer.Produce(input, new Message<string, byte[]> { Key = "hsl/40/415", Value = Encoding.UTF8.GetBytes("not json") });
            producer.Flush(TimeSpan.FromSeconds(10));
        }

        var consumer = NewConsumer(input, output, deadLetter: dlq);
        await consumer.StartAsync(Ct);
        var received = ReadOutput(output, 4);
        var deadLetters = ReadOutput(dlq, 1);
        await consumer.StopAsync(Ct);

        Assert.False(consumer.ExecuteTask!.IsFaulted);
        var vehicle = received
            .Where(message => message.Message.Key == "hsl/40/415")
            .Select(message => EnrichedPositionMessage.Parse(message.Message.Value).Position)
            .ToList();
        Assert.Equal([At("40/415", 0), At("40/415", 1), keptAfterJump], vehicle);
        Assert.Equal(4, received.Count);
        var deadLetter = RawPositionDeadLetterMessage.Parse(Assert.Single(deadLetters).Message.Value);
        Assert.Equal(nameof(System.Text.Json.JsonException), deadLetter.ErrorType);
        Assert.Equal(3, deadLetter.Attempts);
        Assert.Equal("not json"u8.ToArray(), deadLetter.SourceValue);
    }

    [Fact]
    public async Task Accepted_position_is_published_with_its_scheduled_trip_and_source_delay()
    {
        var (input, output) = await CreateTopicsAsync("enriched");
        DateOnly day = new(2026, 11, 5);
        var schedule = new CurrentTripSchedule("hsl", TimeZoneInfo.Utc);
        schedule.Replace(new TripSchedule(
            [day],
            [new ScheduledTrip("1009_gtfs", "1009", 0, 12 * 3600, day)]));
        var position = new VehiclePosition(
            "hsl", "40/415", "1009/0/20261105/12:00:00", "1009", 60.2, 24.9, 8, null, 45, null, _t0);
        Publish(input, position);

        var consumer = NewConsumer(input, output, schedule: schedule);
        await consumer.StartAsync(Ct);
        var message = Assert.Single(ReadOutput(output, 1));
        await consumer.StopAsync(Ct);

        var enriched = EnrichedPositionMessage.Parse(message.Message.Value);
        Assert.Equal(position, enriched.Position);
        Assert.Equal("1009_gtfs", enriched.Schedule!.TripId);
        Assert.Equal(45, enriched.DelaySec);
    }

    [Fact]
    public async Task Confirmed_bunching_is_published_once_to_the_anomaly_topic()
    {
        var (input, output) = await CreateTopicsAsync("bunching");
        var anomaly = "bunching-anomaly";
        await KafkaTopicCreator.EnsureAsync(
            redpanda.BootstrapServers,
            [new TopicDefinition(anomaly, 3, TimeSpan.FromHours(1))],
            Ct);
        DateOnly day = new(2026, 11, 5);
        const int LeaderStart = 12 * 3600;
        const int FollowerStart = LeaderStart + 600;
        var shape = new RouteShape([60.2, 60.2], [24.9, 24.918]);
        var pattern = new StopPattern(
            shape,
            [new StopPoint("start", 1, 60.2, 24.9), new StopPoint("end", 2, 60.2, 24.918)]);
        var leader = new ScheduledTrip(
            "leader-trip",
            "1009",
            0,
            LeaderStart,
            day,
            shape,
            pattern,
            new StopTimetable([new(1, LeaderStart, LeaderStart), new(2, LeaderStart + 1000, LeaderStart + 1000)]));
        var follower = new ScheduledTrip(
            "follower-trip",
            "1009",
            0,
            FollowerStart,
            day,
            shape,
            pattern,
            new StopTimetable([new(1, FollowerStart, FollowerStart), new(2, FollowerStart + 1000, FollowerStart + 1000)]));
        var schedule = new CurrentTripSchedule("hsl", TimeZoneInfo.Utc);
        schedule.Replace(new TripSchedule([day], [leader, follower]));
        var consumer = NewConsumer(input, output, schedule: schedule, anomaly: anomaly);

        using (var producer = NewProducer())
        {
            for (var seconds = 0; seconds <= 35; seconds += 5)
            {
                var at = _t0.AddSeconds(seconds);
                var leaderPosition = new VehiclePosition(
                    "hsl", "leader", "1009/0/20261105/12:00:00", "1009", 60.2, 24.90108, 0, null, null, null, at);
                producer.Produce(
                    input,
                    new Message<string, byte[]>
                    {
                        Key = PositionMessage.Key(leaderPosition),
                        Value = PositionMessage.Value(leaderPosition),
                    });
            }

            for (var seconds = 0; seconds <= 35; seconds += 5)
            {
                var at = _t0.AddSeconds(seconds);
                var followerPosition = new VehiclePosition(
                    "hsl", "follower", "1009/0/20261105/12:10:00", "1009", 60.2, 24.9, 0, null, null, null, at);
                producer.Produce(
                    input,
                    new Message<string, byte[]>
                    {
                        Key = PositionMessage.Key(followerPosition),
                        Value = PositionMessage.Value(followerPosition),
                    });
            }

            producer.Flush(TimeSpan.FromSeconds(10));
        }

        await consumer.StartAsync(Ct);
        var message = Assert.Single(ReadOutput(anomaly, 1));
        await consumer.StopAsync(Ct);

        var bunching = AnomalyEventMessage.ParseBunching(message.Message.Value);
        Assert.Equal("hsl/1009", message.Message.Key);
        Assert.Equal("follower", bunching.FollowerVehicleId);
        Assert.Equal("leader", bunching.LeaderVehicleId);
        Assert.InRange(bunching.HeadwayRatio, 0.09, 0.11);
    }

    private async Task CreateTopicAsync(string name, string config, string value)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = redpanda.BootstrapServers }).Build();
        await admin.CreateTopicsAsync([new TopicSpecification { Name = name, NumPartitions = 3, ReplicationFactor = -1, Configs = new() { [config] = value } }]);
    }

    [Fact]
    public async Task A_message_the_broker_refuses_stops_the_loop_and_nothing_is_committed()
    {
        const string Input = "refused-in", Output = "refused-out";
        await KafkaTopicCreator.EnsureAsync(redpanda.BootstrapServers, [new TopicDefinition(Input, 3, TimeSpan.FromHours(1))], Ct);
        // Smaller than any position: the broker refuses every message for good.
        await CreateTopicAsync(Output, "max.message.bytes", "10");
        Publish(Input, At("40/415", 0), At("40/415", 1), At("40/415", 2));
        var log = new FakeLogger<PositionConsumer>();

        // A short interval, so a commit that does not wait for the delivery would happen before the refusal arrives.
        var consumer = NewConsumer(Input, Output, commitInterval: TimeSpan.FromMilliseconds(50), logger: log);
        await consumer.StartAsync(Ct);
        await Task.WhenAny(consumer.ExecuteTask!, Task.Delay(TimeSpan.FromSeconds(60), Ct));
        await consumer.StopAsync(Ct);

        Assert.True(consumer.ExecuteTask!.IsFaulted);
        Assert.Equal(0, CommittedTotal(Input));
        Assert.Contains(log.Collector.GetSnapshot(), record => record.Message.StartsWith("Since the start:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_time_stamped_by_the_broker_does_not_stop_the_output()
    {
        const string Input = "broker-time-in", Output = "broker-time-out";
        await CreateTopicAsync(Input, "message.timestamp.type", "LogAppendTime");
        await KafkaTopicCreator.EnsureAsync(redpanda.BootstrapServers, [new TopicDefinition(Output, 3, TimeSpan.FromHours(1))], Ct);
        Publish(Input, At("40/415", 0));

        var consumer = NewConsumer(Input, Output);
        await consumer.StartAsync(Ct);
        var received = ReadOutput(Output, 1);
        await consumer.StopAsync(Ct);

        Assert.False(consumer.ExecuteTask!.IsFaulted);
        Assert.Single(received);
    }

    [Fact]
    public async Task The_initializer_declares_the_configured_topics_with_the_partitions_of_the_real_ones()
    {
        var initializer = new ProcessorTopicInitializer(
            Options.Create(new ProcessorKafkaOptions
            {
                BootstrapServers = redpanda.BootstrapServers,
                InputTopic = "init-in",
                OutputTopic = "init-out",
                AnomalyEventsTopic = "init-anomaly",
            }),
            NullLogger<ProcessorTopicInitializer>.Instance);

        await initializer.StartAsync(Ct);

        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = redpanda.BootstrapServers }).Build();
        Assert.Equal(Topics.PositionsRaw.Partitions, Assert.Single(admin.GetMetadata("init-in", TimeSpan.FromSeconds(10)).Topics).Partitions.Count);
        Assert.Equal(Topics.PositionsEnriched.Partitions, Assert.Single(admin.GetMetadata("init-out", TimeSpan.FromSeconds(10)).Topics).Partitions.Count);
        Assert.Equal(Topics.EventsAnomaly.Partitions, Assert.Single(admin.GetMetadata("init-anomaly", TimeSpan.FromSeconds(10)).Topics).Partitions.Count);
    }

    [Fact]
    public async Task Metrics_count_every_verdict_and_lag_falls_to_zero()
    {
        var factory = _services.GetRequiredService<IMeterFactory>();
        using var messages = new MetricCollector<long>(factory, ProcessorMetrics.MeterName, "transitpulse.processor.messages");
        using var lagTime = new MetricCollector<double>(factory, ProcessorMetrics.MeterName, "transitpulse.processor.lag_time");
        using var lag = new MetricCollector<long>(factory, ProcessorMetrics.MeterName, "transitpulse.processor.lag");
        var (input, output) = await CreateTopicsAsync("metrics");
        Publish(input, At("40/415", 5), At("40/415", 1), At("40/415", 6, lat: 61.5), At("40/415", 7));

        var consumer = NewConsumer(input, output);
        await consumer.StartAsync(Ct);
        ReadOutput(output, 2);

        // The lag is updated once a second, and the client learns the high watermark from its fetches.
        lag.RecordObservableInstruments();
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (lag.LastMeasurement is not { Value: 0 } && DateTime.UtcNow < deadline)
        {
            await Task.Delay(200, Ct);
            lag.RecordObservableInstruments();
        }

        await consumer.StopAsync(Ct);

        int Count(string verdict) => messages.GetMeasurementSnapshot().Count(m => (string?)m.Tags["verdict"] == verdict);
        Assert.Equal(2, Count("accepted"));
        Assert.Equal(1, Count("out_of_order"));
        Assert.Equal(1, Count("impossible_jump"));
        Assert.Equal(4, lagTime.GetMeasurementSnapshot().Count);
        Assert.Equal(0, lag.LastMeasurement?.Value);
    }

    [Fact]
    public async Task A_vehicle_keeps_its_partition_number_from_input_to_output()
    {
        var (input, output) = await CreateTopicsAsync("partition");
        VehiclePosition[] positions = [.. Enumerable.Range(0, 12).Select(vehicle => At($"40/{vehicle}", 0))];
        Publish(input, positions);

        var consumer = NewConsumer(input, output);
        await consumer.StartAsync(Ct);
        var outputMessages = ReadOutput(output, positions.Length);
        await consumer.StopAsync(Ct);
        var inputMessages = ReadOutput(input, positions.Length);

        Assert.Equal(positions.Length, outputMessages.Count);
        Assert.Equal(
            inputMessages.Select(message => (message.Message.Key, message.Partition.Value)).Order(),
            outputMessages.Select(message => (message.Message.Key, message.Partition.Value)).Order());
    }

    [Fact]
    public async Task After_a_clean_stop_the_next_start_continues_without_repeating()
    {
        var (input, output) = await CreateTopicsAsync("restart");
        // Same store as Redis in production: a new empty Memory store would fail closed after committed offsets.
        var checkpoints = new MemoryProcessorCheckpointStore();
        Publish(input, [.. Enumerable.Range(0, 5).Select(s => At("40/415", s))]);

        var first = NewConsumer(input, output, checkpoints: checkpoints);
        await first.StartAsync(Ct);
        Assert.Equal(5, ReadOutput(output, 5).Count);
        await first.StopAsync(Ct);
        Assert.Equal(5, CommittedTotal(input));

        Publish(input, [.. Enumerable.Range(5, 3).Select(s => At("40/415", s))]);
        var second = NewConsumer(input, output, checkpoints: checkpoints);
        await second.StartAsync(Ct);
        var received = ReadOutput(output, 8);
        await second.StopAsync(Ct);

        Assert.False(second.ExecuteTask!.IsFaulted);
        Assert.Equal(8, received.Count);
        Assert.Equal(8, CommittedTotal(input));
    }

    [Fact]
    public async Task Checkpoint_is_saved_after_output_delivery_and_before_offset_commit()
    {
        var (input, output) = await CreateTopicsAsync("checkpoint-order");
        Publish(input, [.. Enumerable.Range(0, 5).Select(s => At("40/415", s))]);
        long? committedAtFirstSave = null;
        var checkpoints = new MemoryProcessorCheckpointStore
        {
            OnSave = _ => committedAtFirstSave ??= CommittedTotal(input),
        };

        var consumer = NewConsumer(input, output, checkpoints: checkpoints);
        await consumer.StartAsync(Ct);
        Assert.Equal(5, ReadOutput(output, 5).Count);
        await consumer.StopAsync(Ct);

        Assert.Equal(0, committedAtFirstSave);
        Assert.True(checkpoints.Value.HasValue);
        Assert.Equal(5, CommittedTotal(input));
    }

    [Fact]
    public async Task Restart_uses_checkpoint_when_process_fails_after_save_before_offset_commit()
    {
        var (input, output) = await CreateTopicsAsync("checkpoint-failure");
        Publish(input, [.. Enumerable.Range(0, 3).Select(s => At("40/415", s))]);
        var checkpoints = new MemoryProcessorCheckpointStore();
        var barrier = new FaultingCommitBarrier
        {
            Fault = new InvalidOperationException("crash after checkpoint"),
        };
        var consumer = NewConsumer(input, output, checkpoints: checkpoints, commitBarrier: barrier);

        await consumer.StartAsync(Ct);
        var delivered = ReadOutput(output, 3).Count;
        await consumer.StopAsync(Ct);

        Assert.Equal(3, delivered);
        Assert.True(consumer.ExecuteTask!.IsFaulted);
        Assert.IsType<InvalidOperationException>(consumer.ExecuteTask.Exception!.GetBaseException());
        Assert.Equal(0, CommittedTotal(input));
        var saved = Assert.Single(checkpoints.Value!.Value.Partitions);
        Assert.Equal(delivered, saved.State.NextOffset);

        var endBeforeRestart = TopicEndOffsets(output);
        barrier.Fault = null;
        var loadsBeforeRestart = checkpoints.LoadCount;
        var restarted = NewConsumer(input, output, checkpoints: checkpoints, commitBarrier: barrier);
        await restarted.StartAsync(Ct);
        var restoreDeadline = DateTime.UtcNow.AddSeconds(15);
        while (checkpoints.LoadCount == loadsBeforeRestart && DateTime.UtcNow < restoreDeadline)
        {
            await Task.Delay(100, Ct);
        }

        Assert.True(checkpoints.LoadCount > loadsBeforeRestart, "The restarted consumer did not load its checkpoint in time.");
        // Checkpoint already covered the three messages: resume must not republish them.
        Assert.Empty(ReadFromOffsets(output, endBeforeRestart, expected: 0));
        Publish(input, [.. Enumerable.Range(3, 2).Select(s => At("40/415", s))]);
        var continued = ReadFromOffsets(output, endBeforeRestart, expected: 2);
        await restarted.StopAsync(Ct);

        Assert.False(restarted.ExecuteTask!.IsFaulted);
        Assert.Equal(2, continued.Count);
        Assert.Equal(
            [_t0.AddSeconds(3), _t0.AddSeconds(4)],
            continued
                .Select(message => EnrichedPositionMessage.Parse(message.Message.Value).Position.ObservedAt)
                .Order()
                .ToList());
        Assert.Equal(5, CommittedTotal(input));
    }

    [Fact]
    public async Task Missing_checkpoint_after_committed_offsets_fails_closed()
    {
        var (input, output) = await CreateTopicsAsync("missing-checkpoint");
        Publish(input, [.. Enumerable.Range(0, 3).Select(s => At("40/415", s))]);
        var checkpoints = new MemoryProcessorCheckpointStore();

        var first = NewConsumer(input, output, checkpoints: checkpoints);
        await first.StartAsync(Ct);
        Assert.Equal(3, ReadOutput(output, 3).Count);
        await first.StopAsync(Ct);
        Assert.False(first.ExecuteTask!.IsFaulted);
        Assert.Equal(3, CommittedTotal(input));
        Assert.True(checkpoints.Value.HasValue);

        checkpoints.Value = null;
        var restarted = NewConsumer(input, output, checkpoints: checkpoints);
        await restarted.StartAsync(Ct);
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!restarted.ExecuteTask!.IsCompleted && DateTime.UtcNow < deadline)
        {
            await Task.Delay(100, Ct);
        }

        Assert.True(restarted.ExecuteTask.IsFaulted);
        Assert.Contains(
            "checkpoint is missing",
            restarted.ExecuteTask.Exception!.GetBaseException().Message,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Partitions_move_between_instances_without_losses_or_repeats()
    {
        var (input, output) = await CreateTopicsAsync("rebalance");
        var firstLog = new FakeLogger<PositionConsumer>();
        // Shared like Redis: each instance must see the other's saves or fail-closed kills the joiner.
        var checkpoints = new MemoryProcessorCheckpointStore();
        var published = 0;

        // Every vehicle's positions are one apart in time, so each batch is new for all of them.
        void PublishRound(int round) => Publish(input, [.. Enumerable.Range(0, 12).Select(vehicle => At($"40/{vehicle}", round))]);

        var first = NewConsumer(input, output, logger: firstLog, checkpoints: checkpoints);
        await first.StartAsync(Ct);
        PublishRound(0);
        published += 12;
        Assert.Equal(published, ReadOutput(output, published).Count);

        var second = NewConsumer(input, output, checkpoints: checkpoints);
        await second.StartAsync(Ct);
        await WaitForMembersAsync($"{input}-group", 2);

        PublishRound(1);
        published += 12;
        Assert.Equal(published, ReadOutput(output, published).Count);

        // Cooperative: the first instance gave up only what moved, not all three partitions.
        var revoked = Assert.Single(firstLog.Collector.GetSnapshot(), record => record.Message.StartsWith("Partitions revoked", StringComparison.Ordinal));
        Assert.InRange(revoked.Message.Split(',').Length, 1, 2);

        await second.StopAsync(Ct);
        await WaitForMembersAsync($"{input}-group", 1);

        PublishRound(2);
        published += 12;
        var received = ReadOutput(output, published);
        await first.StopAsync(Ct);

        Assert.False(first.ExecuteTask!.IsFaulted);
        Assert.False(second.ExecuteTask!.IsFaulted);
        // No loss and no repeat: the commit interval is an hour, so only the commits at the handovers avoid repeats.
        Assert.Equal(published, received.Count);
        Assert.Equal(
            published,
            received
                .Select(message => (message.Message.Key, EnrichedPositionMessage.Parse(message.Message.Value).Position.ObservedAt))
                .Distinct()
                .Count());
    }

    /// <summary>Waits until the group has that many members and each of them holds at least one partition.</summary>
    private async Task WaitForMembersAsync(string group, int members)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = redpanda.BootstrapServers }).Build();
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < deadline)
        {
            var description = await admin.DescribeConsumerGroupsAsync([group]);
            var current = description.ConsumerGroupDescriptions[0].Members;
            if (current.Count == members && current.All(member => member.Assignment.TopicPartitions.Count > 0))
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), Ct);
        }

        Assert.Fail($"The group {group} did not reach {members} members with partitions in time.");
    }

    [Fact]
    public async Task Progress_is_committed_on_the_interval_while_running()
    {
        var (input, output) = await CreateTopicsAsync("interval");
        Publish(input, [.. Enumerable.Range(0, 5).Select(s => At("40/415", s))]);

        var consumer = NewConsumer(input, output, commitInterval: TimeSpan.FromMilliseconds(200));
        await consumer.StartAsync(Ct);
        ReadOutput(output, 5);

        // Read while the loop is still running: only the timer can have committed by now.
        var committed = CommittedTotal(input);
        await consumer.StopAsync(Ct);

        Assert.Equal(5, committed);
    }

    private Dictionary<int, long> TopicEndOffsets(string topic)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = redpanda.BootstrapServers }).Build();
        using var client = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = redpanda.BootstrapServers,
            GroupId = $"watermark-{Guid.NewGuid():N}",
        }).Build();
        var meta = admin.GetMetadata(topic, TimeSpan.FromSeconds(10));
        var ends = new Dictionary<int, long>();
        foreach (var partition in meta.Topics[0].Partitions)
        {
            var high = client.QueryWatermarkOffsets(new TopicPartition(topic, partition.PartitionId), TimeSpan.FromSeconds(10)).High;
            ends[partition.PartitionId] = high.IsSpecial ? 0 : high.Value;
        }

        return ends;
    }

    private List<ConsumeResult<string, byte[]>> ReadFromOffsets(string topic, Dictionary<int, long> start, int expected)
    {
        using var reader = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = redpanda.BootstrapServers,
            GroupId = $"reader-{Guid.NewGuid():N}",
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
            EnablePartitionEof = true,
        }).Build();
        reader.Assign(start.Select(pair => new TopicPartitionOffset(topic, pair.Key, pair.Value)));

        var received = new List<ConsumeResult<string, byte[]>>();
        // expected 0: a short quiet window must stay empty. expected > 0: wait until they arrive.
        var deadline = DateTime.UtcNow.AddSeconds(expected == 0 ? 2 : 30);
        while (DateTime.UtcNow < deadline && (expected == 0 || received.Count < expected))
        {
            if (reader.Consume(TimeSpan.FromMilliseconds(200)) is { IsPartitionEOF: false } result)
            {
                received.Add(result);
                if (expected == 0)
                {
                    break;
                }
            }
        }

        reader.Close();
        return received;
    }

    private sealed class MemoryProcessorCheckpointStore : IProcessorCheckpointStore
    {
        public ProcessorCheckpointSnapshot? Value { get; set; }

        public Action<ProcessorCheckpointSnapshot>? OnSave { get; init; }

        public Exception? SaveFailure { get; set; }

        public int LoadCount { get; private set; }

        public ProcessorCheckpointSnapshot? Load()
        {
            LoadCount++;
            return Value;
        }

        public long Save(ProcessorCheckpointSnapshot snapshot)
        {
            Value = snapshot;
            OnSave?.Invoke(snapshot);
            if (SaveFailure is not null)
            {
                throw SaveFailure;
            }

            return 0;
        }
    }

    private sealed class FaultingCommitBarrier : ICommitBarrier
    {
        public Exception? Fault { get; set; }

        public void AfterCheckpointSaved()
        {
            if (Fault is not null)
            {
                throw Fault;
            }
        }
    }
}
