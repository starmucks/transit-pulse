using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using StackExchange.Redis;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Alerts;
using TransitPulse.Infrastructure.Database;
using TransitPulse.Integration.Tests.Postgres;
using TransitPulse.Integration.Tests.Redis;
using TransitPulse.Worker.Alerts;

namespace TransitPulse.Integration.Tests.Alerts;

/// <summary>C4: redelivery of the same alert must not produce a second messenger notification.</summary>
public sealed class AlertDispatchC4Tests(PostgresFixture postgres, RedisFixture redis)
    : IClassFixture<PostgresFixture>, IClassFixture<RedisFixture>, IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ConnectionMultiplexer? _connection;

    public async ValueTask InitializeAsync() =>
        _connection = await ConnectionMultiplexer.ConnectAsync(redis.ConnectionString);

    public ValueTask DisposeAsync()
    {
        _connection?.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Redelivery_of_the_same_dedup_key_sends_only_one_notification()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new AlertOutboxStore(database);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var channel = new RecordingMessengerChannel();
        var dispatcher = CreateDispatcher(store, channel, time);

        const string dedupKey = "incident:hsl/1009+55/20261130T1200Z:chat-1";
        var dueAt = time.GetUtcNow();
        Assert.True(await store.EnqueueAsync(dedupKey, "chat-1", "Corridor delay on 1009/55", dueAt, Ct));
        Assert.False(await store.EnqueueAsync(dedupKey, "chat-1", "Corridor delay on 1009/55", dueAt, Ct));

        Assert.Equal(1, await dispatcher.DispatchDueAsync(Ct));
        Assert.Equal(0, await dispatcher.DispatchDueAsync(Ct));

        var sent = Assert.Single(channel.Sent);
        Assert.Equal(dedupKey, sent.DedupKey);
        Assert.Equal("chat-1", sent.Recipient);
    }

    [Fact]
    public async Task Expired_sending_lease_with_done_redis_key_is_suppressed_not_resent()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new AlertOutboxStore(database);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var channel = new RecordingMessengerChannel();
        var dispatcher = CreateDispatcher(store, channel, time);

        const string dedupKey = "incident:hsl/55+1009/20261130T1215Z:chat-9";
        Assert.True(await store.EnqueueAsync(dedupKey, "chat-9", "body", time.GetUtcNow(), Ct));
        Assert.Equal(1, await dispatcher.DispatchDueAsync(Ct));
        Assert.Single(channel.Sent);

        // Crash after MarkDone but before MarkSent: row stuck in sending; Redis already done.
        await using (var reset = database.CreateCommand(
            """
            UPDATE public.alert_outbox
            SET status = 'sending', sent_at = NULL, lease_until = $1, next_attempt_at = $1
            WHERE dedup_key = $2
            """))
        {
            reset.Parameters.Add(new NpgsqlParameter { Value = time.GetUtcNow().AddMinutes(-1) });
            reset.Parameters.Add(new NpgsqlParameter { Value = dedupKey });
            await reset.ExecuteNonQueryAsync(Ct);
        }

        Assert.Equal(1, await dispatcher.DispatchDueAsync(Ct));
        Assert.Single(channel.Sent);

        await using var status = database.CreateCommand(
            "SELECT status FROM public.alert_outbox WHERE dedup_key = $1");
        status.Parameters.Add(new NpgsqlParameter { Value = dedupKey });
        Assert.Equal("suppressed", await status.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task In_flight_redis_claim_requeues_without_second_send()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new AlertOutboxStore(database);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var channel = new RecordingMessengerChannel();
        var dispatcher = CreateDispatcher(store, channel, time);

        const string dedupKey = "incident:hsl/22+55/20261130T1245Z:chat-3";
        Assert.True(await store.EnqueueAsync(dedupKey, "chat-3", "body", time.GetUtcNow(), Ct));

        // Simulate another Worker holding an in-flight claim while this row is reclaimable.
        Assert.NotNull(await new RedisAlertDedup(_connection!, TimeSpan.FromMinutes(2), TimeSpan.FromHours(24))
            .TryClaimAsync(dedupKey, Ct));
        await using (var reset = database.CreateCommand(
            """
            UPDATE public.alert_outbox
            SET status = 'sending', lease_until = $1
            WHERE dedup_key = $2
            """))
        {
            reset.Parameters.Add(new NpgsqlParameter { Value = time.GetUtcNow().AddMinutes(-1) });
            reset.Parameters.Add(new NpgsqlParameter { Value = dedupKey });
            await reset.ExecuteNonQueryAsync(Ct);
        }

        Assert.Equal(1, await dispatcher.DispatchDueAsync(Ct));
        Assert.Empty(channel.Sent);

        await using var status = database.CreateCommand(
            "SELECT status, attempt_count FROM public.alert_outbox WHERE dedup_key = $1");
        status.Parameters.Add(new NpgsqlParameter { Value = dedupKey });
        await using var reader = await status.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        Assert.Equal("pending", reader.GetString(0));
        Assert.Equal(0, reader.GetInt32(1));
    }

    [Fact]
    public async Task Failed_send_releases_redis_and_retries_once()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new AlertOutboxStore(database);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var channel = new FailOnceMessengerChannel();
        var options = DefaultOptions();
        options.RetryBaseDelay = TimeSpan.FromSeconds(5);
        options.MaxAttempts = 3;
        var dispatcher = new AlertDispatcher(
            store,
            new RedisAlertDedup(_connection!, options.ProcessingLease, options.DedupTtl),
            channel,
            Options.Create(options),
            time);

        const string dedupKey = "incident:hsl/1009+55/20261130T1230Z:chat-2";
        Assert.True(await store.EnqueueAsync(dedupKey, "chat-2", "body", time.GetUtcNow(), Ct));
        Assert.Equal(1, await dispatcher.DispatchDueAsync(Ct));
        Assert.Empty(channel.Sent);

        time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(1, await dispatcher.DispatchDueAsync(Ct));
        Assert.Single(channel.Sent);

        await using var status = database.CreateCommand(
            "SELECT status, attempt_count FROM public.alert_outbox WHERE dedup_key = $1");
        status.Parameters.Add(new NpgsqlParameter { Value = dedupKey });
        await using var reader = await status.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        Assert.Equal("sent", reader.GetString(0));
        Assert.Equal(1, reader.GetInt32(1));
    }

    [Fact]
    public async Task Post_send_mark_sent_failure_does_not_release_or_resend()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new FailMarkSentStore(database);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var channel = new RecordingMessengerChannel();
        var dispatcher = CreateDispatcher(store, channel, time);

        const string dedupKey = "incident:hsl/1009+55/20261130T1300Z:chat-4";
        Assert.True(await store.EnqueueAsync(dedupKey, "chat-4", "body", time.GetUtcNow(), Ct));
        Assert.Equal(1, await dispatcher.DispatchDueAsync(Ct));
        Assert.Single(channel.Sent);

        // Lease expired; Redis should be done so reclaim suppresses instead of sending again.
        await using (var reset = database.CreateCommand(
            """
            UPDATE public.alert_outbox
            SET status = 'sending', lease_until = $1
            WHERE dedup_key = $2
            """))
        {
            reset.Parameters.Add(new NpgsqlParameter { Value = time.GetUtcNow().AddMinutes(-1) });
            reset.Parameters.Add(new NpgsqlParameter { Value = dedupKey });
            await reset.ExecuteNonQueryAsync(Ct);
        }

        store.FailMarkSent = false;
        Assert.Equal(1, await dispatcher.DispatchDueAsync(Ct));
        Assert.Single(channel.Sent);
    }

    [Fact]
    public async Task Lost_redis_ownership_after_send_still_forces_done_barrier()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new AlertOutboxStore(database);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var channel = new RecordingMessengerChannel();
        var options = DefaultOptions();
        var dedup = new ExpireClaimOnMarkDoneDedup(_connection!, options.ProcessingLease, options.DedupTtl);
        var dispatcher = new AlertDispatcher(store, dedup, channel, Options.Create(options), time);

        const string dedupKey = "incident:hsl/1009+55/20261130T1315Z:chat-5";
        Assert.True(await store.EnqueueAsync(dedupKey, "chat-5", "body", time.GetUtcNow(), Ct));
        Assert.Equal(1, await dispatcher.DispatchDueAsync(Ct));
        Assert.Single(channel.Sent);
        Assert.Equal(AlertDedupKeyState.Done, await dedup.InspectAsync(dedupKey, Ct));

        // Crash before MarkSent with expired Postgres lease; Redis done barrier must suppress.
        await using (var reset = database.CreateCommand(
            """
            UPDATE public.alert_outbox
            SET status = 'sending', sent_at = NULL, lease_until = $1
            WHERE dedup_key = $2
            """))
        {
            reset.Parameters.Add(new NpgsqlParameter { Value = time.GetUtcNow().AddMinutes(-1) });
            reset.Parameters.Add(new NpgsqlParameter { Value = dedupKey });
            await reset.ExecuteNonQueryAsync(Ct);
        }

        Assert.Equal(1, await dispatcher.DispatchDueAsync(Ct));
        Assert.Single(channel.Sent);
    }

    [Fact]
    public async Task Sending_row_with_null_lease_until_is_reclaimed()
    {
        var database = await postgres.CreateDatabaseAsync();
        await SchemaMigrator.MigrateAsync(database, Ct);
        var store = new AlertOutboxStore(database);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var channel = new RecordingMessengerChannel();
        var dispatcher = CreateDispatcher(store, channel, time);

        const string dedupKey = "incident:hsl/7+9/20261130T1330Z:chat-6";
        Assert.True(await store.EnqueueAsync(dedupKey, "chat-6", "body", time.GetUtcNow(), Ct));
        await using (var reset = database.CreateCommand(
            """
            UPDATE public.alert_outbox
            SET status = 'sending', lease_until = NULL
            WHERE dedup_key = $1
            """))
        {
            reset.Parameters.Add(new NpgsqlParameter { Value = dedupKey });
            await reset.ExecuteNonQueryAsync(Ct);
        }

        Assert.Equal(1, await dispatcher.DispatchDueAsync(Ct));
        Assert.Single(channel.Sent);
    }

    private AlertDispatcher CreateDispatcher(
        AlertOutboxStore store,
        IMessengerChannel channel,
        FakeTimeProvider time)
    {
        var options = DefaultOptions();
        return new AlertDispatcher(
            store,
            new RedisAlertDedup(_connection!, options.ProcessingLease, options.DedupTtl),
            channel,
            Options.Create(options),
            time);
    }

    private static AlertDispatchOptions DefaultOptions() => new()
    {
        BatchSize = 10,
        DedupTtl = TimeSpan.FromHours(24),
        ProcessingLease = TimeSpan.FromMinutes(2),
        MaxAttempts = 8,
        RetryBaseDelay = TimeSpan.FromSeconds(5),
        RetryMaxDelay = TimeSpan.FromMinutes(15),
    };

    private sealed class RecordingMessengerChannel : IMessengerChannel
    {
        public List<MessengerMessage> Sent { get; } = [];

        public Task SendAsync(MessengerMessage message, CancellationToken cancellationToken)
        {
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class FailOnceMessengerChannel : IMessengerChannel
    {
        private int _attempts;
        public List<MessengerMessage> Sent { get; } = [];

        public Task SendAsync(MessengerMessage message, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _attempts) == 1)
            {
                throw new InvalidOperationException("transient messenger failure");
            }

            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class FailMarkSentStore(NpgsqlDataSource dataSource) : AlertOutboxStore(dataSource)
    {
        public bool FailMarkSent { get; set; } = true;

        public override Task<bool> MarkSentAsync(Guid id, DateTimeOffset sentAt, CancellationToken cancellationToken)
        {
            if (FailMarkSent)
            {
                throw new InvalidOperationException("transient mark-sent failure");
            }

            return base.MarkSentAsync(id, sentAt, cancellationToken);
        }
    }

    /// <summary>Simulates an expired Redis processing lease between Send and MarkDone.</summary>
    private sealed class ExpireClaimOnMarkDoneDedup(
        IConnectionMultiplexer connection,
        TimeSpan processingLease,
        TimeSpan dedupTtl) : RedisAlertDedup(connection, processingLease, dedupTtl)
    {
        private readonly IDatabase _database = connection.GetDatabase();

        public override async Task<bool> MarkDoneAsync(
            string dedupKey,
            string token,
            CancellationToken cancellationToken)
        {
            await _database.KeyDeleteAsync(Key(dedupKey));
            return false;
        }
    }
}
