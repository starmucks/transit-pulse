namespace TransitPulse.Api.Map;

internal sealed record ActivitySnapshot(int Subscriptions, long[] ChangesPerSecond, long TickErrors);

/// <summary>One minute of anonymous map activity per API process, excluding the current partial second.</summary>
internal sealed class MapActivity(TimeProvider clock)
{
    private const int Window = 60;
    private readonly long _origin = clock.GetTimestamp();
    private readonly Lock _gate = new();
    private readonly (long Second, long Changes, long Errors)[] _slots = new (long, long, long)[Window + 1];

    private long Second => clock.GetElapsedTime(_origin).Ticks / TimeSpan.TicksPerSecond;

    internal void Record(int changes, bool failed = false)
    {
        lock (_gate)
        {
            var now = Second;
            ref var slot = ref _slots[now % _slots.Length];
            if (slot.Second != now)
            {
                slot = (now, 0, 0);
            }

            slot.Changes += changes;
            slot.Errors += failed ? 1 : 0;
        }
    }

    internal ActivitySnapshot Read(int subscriptions)
    {
        lock (_gate)
        {
            var end = Second;
            var changes = new long[Math.Min(Window, end)];
            long errors = 0;
            for (var i = 0; i < changes.Length; i++)
            {
                var second = end - changes.Length + i;
                var slot = _slots[second % _slots.Length];
                if (slot.Second == second)
                {
                    changes[i] = slot.Changes;
                    errors += slot.Errors;
                }
            }

            return new ActivitySnapshot(subscriptions, changes, errors);
        }
    }
}
