using TransitPulse.Domain;
using TransitPulse.Ingestor.Pipeline;

namespace TransitPulse.Ingestor.Tests.Pipeline;

/// <summary>In-memory dual-mode gate for pipeline session tests.</summary>
internal sealed class MemorySourceModeController : ISourceModeController
{
    private readonly object _gate = new();
    private readonly List<TaskCompletionSource> _waiters = [];
    private string _mode;
    private long _epoch;
    private string _status;

    public MemorySourceModeController(string initialMode = DemoSourceProtocol.Live)
    {
        _mode = initialMode;
        _status = initialMode;
    }

    public string Status
    {
        get
        {
            lock (_gate)
            {
                return _status;
            }
        }
    }

    public SourceModeSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                return new SourceModeSnapshot(_mode, _epoch);
            }
        }
    }

    public void SetStatus(string status)
    {
        lock (_gate)
        {
            _status = status;
        }
    }

    public void NotifyReplayComplete() => SetStatus(DemoSourceProtocol.ReplayComplete);

    public Task WaitForChangeAsync(SourceModeSnapshot seen, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!string.Equals(_mode, seen.Mode, StringComparison.Ordinal) || _epoch != seen.Epoch)
            {
                return Task.CompletedTask;
            }

            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiters.Add(tcs);
            cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
            return tcs.Task;
        }
    }

    public void Request(string mode)
    {
        List<TaskCompletionSource> release;
        lock (_gate)
        {
            _mode = mode;
            _epoch++;
            _status = DemoSourceProtocol.Switching;
            release = [.. _waiters];
            _waiters.Clear();
        }

        foreach (var waiter in release)
        {
            waiter.TrySetResult();
        }
    }
}
