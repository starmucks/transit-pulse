using StackExchange.Redis;
using TransitPulse.Domain;

namespace TransitPulse.Ingestor.Pipeline;

/// <summary>
/// Watches the demo desired-mode key and epoch. Polling avoids a dedicated subscription thread and works with the
/// multiplexer Aspire registers for dual mode.
/// </summary>
internal sealed partial class RedisSourceModeController : ISourceModeController, IHostedService, IDisposable
{
    private static readonly TimeSpan _pollInterval = TimeSpan.FromMilliseconds(250);

    private readonly IDatabase _database;
    private readonly TimeProvider _time;
    private readonly ILogger<RedisSourceModeController> _logger;
    private readonly string _initialDesired;
    private readonly object _gate = new();
    private readonly List<Waiter> _waiters = [];

    private string _desired;
    private long _epoch;
    private CancellationTokenSource? _pollCts;
    private Task? _pollTask;

    public RedisSourceModeController(
        IConnectionMultiplexer connection,
        IConfiguration configuration,
        TimeProvider time,
        ILogger<RedisSourceModeController> logger)
    {
        _database = connection.GetDatabase();
        _time = time;
        _logger = logger;
        var configured = configuration["Demo:InitialSource"]?.Trim().ToLowerInvariant();
        _initialDesired = configured is DemoSourceProtocol.Replay
            ? DemoSourceProtocol.Replay
            : DemoSourceProtocol.Live;
        _desired = _initialDesired;
    }

    /// <inheritdoc />
    public SourceModeSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                return new SourceModeSnapshot(_desired, _epoch);
            }
        }
    }

    /// <inheritdoc />
    public void SetStatus(string status)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        try
        {
            _database.StringSet(DemoSourceProtocol.StatusKey, status);
        }
        catch (Exception ex)
        {
            LogStatusFailed(ex, status);
        }
    }

    /// <inheritdoc />
    public void NotifyReplayComplete() => SetStatus(DemoSourceProtocol.ReplayComplete);

    /// <inheritdoc />
    public Task WaitForChangeAsync(SourceModeSnapshot seen, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!SnapshotEqualsLocked(seen))
            {
                return Task.CompletedTask;
            }

            var waiter = new Waiter(seen, cancellationToken);
            _waiters.Add(waiter);
            return waiter.Task;
        }
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!_database.KeyExists(DemoSourceProtocol.DesiredKey))
            {
                _database.StringSet(DemoSourceProtocol.DesiredKey, _initialDesired);
            }
            else if (_database.StringGet(DemoSourceProtocol.DesiredKey) is { HasValue: true } existing
                     && existing.ToString() is DemoSourceProtocol.Live or DemoSourceProtocol.Replay)
            {
                _desired = existing.ToString()!;
            }

            if (_database.StringGet(DemoSourceProtocol.EpochKey) is { HasValue: true } epochValue
                && long.TryParse(epochValue.ToString(), out var epoch))
            {
                _epoch = epoch;
            }
        }
        catch (Exception ex)
        {
            LogSeedFailed(ex);
        }

        SetStatus(_desired);
        _pollCts = new CancellationTokenSource();
        _pollTask = PollAsync(_pollCts.Token);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_pollCts is null)
        {
            return;
        }

        await _pollCts.CancelAsync();
        if (_pollTask is not null)
        {
            try
            {
                await _pollTask.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => _pollCts?.Dispose();

    private async Task PollAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var desiredValue = await _database.StringGetAsync(DemoSourceProtocol.DesiredKey);
                var epochValue = await _database.StringGetAsync(DemoSourceProtocol.EpochKey);
                var epoch = epochValue.HasValue && long.TryParse(epochValue.ToString(), out var parsed)
                    ? parsed
                    : 0L;
                if (desiredValue.HasValue)
                {
                    var mode = desiredValue.ToString();
                    if (mode is DemoSourceProtocol.Live or DemoSourceProtocol.Replay)
                    {
                        Apply(mode, epoch);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPollFailed(ex);
            }

            try
            {
                await Task.Delay(_pollInterval, _time, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void Apply(string mode, long epoch)
    {
        List<Waiter>? release = null;
        lock (_gate)
        {
            if (string.Equals(_desired, mode, StringComparison.Ordinal) && _epoch == epoch)
            {
                return;
            }

            var modeChanged = !string.Equals(_desired, mode, StringComparison.Ordinal);
            _desired = mode;
            _epoch = epoch;
            release = [.. _waiters];
            _waiters.Clear();
            if (modeChanged)
            {
                LogDesiredChanged(mode);
            }
        }

        foreach (var waiter in release)
        {
            waiter.TrySetResult();
        }
    }

    private bool SnapshotEqualsLocked(SourceModeSnapshot seen) =>
        string.Equals(_desired, seen.Mode, StringComparison.Ordinal) && _epoch == seen.Epoch;

    private sealed class Waiter
    {
        private readonly TaskCompletionSource _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationTokenRegistration _registration;

        public Waiter(SourceModeSnapshot seen, CancellationToken cancellationToken)
        {
            Seen = seen;
            _registration = cancellationToken.Register(static state =>
            {
                var self = (Waiter)state!;
                self._tcs.TrySetCanceled();
            }, this);
        }

        public SourceModeSnapshot Seen { get; }

        public Task Task => _tcs.Task;

        public void TrySetResult()
        {
            _registration.Dispose();
            _tcs.TrySetResult();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo source desired mode is now {Mode}")]
    private partial void LogDesiredChanged(string mode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to publish demo source status {Status}")]
    private partial void LogStatusFailed(Exception exception, string status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to seed demo source desired mode from Redis")]
    private partial void LogSeedFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to poll demo source desired mode from Redis")]
    private partial void LogPollFailed(Exception exception);
}
