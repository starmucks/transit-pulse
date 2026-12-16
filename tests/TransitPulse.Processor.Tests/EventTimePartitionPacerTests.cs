namespace TransitPulse.Processor.Tests;

public sealed class EventTimePartitionPacerTests
{
    private static readonly DateTimeOffset _t0 = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Zero_pause_skew_disables_pacing()
    {
        var pacer = new EventTimePartitionPacer(TimeSpan.Zero, TimeSpan.Zero);
        var latest = new Dictionary<int, DateTimeOffset>
        {
            [0] = _t0,
            [1] = _t0.AddSeconds(60),
        };

        var (pause, resume) = pacer.Decide(latest, assignedCount: 2);

        Assert.Empty(pause);
        Assert.Empty(resume);
        Assert.Equal(0, pacer.PausedCount);
    }

    [Fact]
    public void Incomplete_assignment_does_not_pause()
    {
        var pacer = new EventTimePartitionPacer(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(10));
        var latest = new Dictionary<int, DateTimeOffset>
        {
            [0] = _t0,
            [1] = _t0.AddSeconds(60),
        };

        var (pause, resume) = pacer.Decide(latest, assignedCount: 3);

        Assert.Empty(pause);
        Assert.Empty(resume);
    }

    [Fact]
    public void Partition_ahead_of_floor_is_paused_and_resumed_with_hysteresis()
    {
        var pacer = new EventTimePartitionPacer(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(10));
        var latest = new Dictionary<int, DateTimeOffset>
        {
            [0] = _t0,
            [1] = _t0.AddSeconds(25),
        };

        var (pause, resume) = pacer.Decide(latest, assignedCount: 2);
        Assert.Equal([1], pause);
        Assert.Empty(resume);
        Assert.Equal(1, pacer.PausedCount);

        latest[1] = _t0.AddSeconds(15);
        (pause, resume) = pacer.Decide(latest, assignedCount: 2);
        Assert.Empty(pause);
        Assert.Empty(resume);
        Assert.Equal(1, pacer.PausedCount);

        latest[1] = _t0.AddSeconds(5);
        (pause, resume) = pacer.Decide(latest, assignedCount: 2);
        Assert.Empty(pause);
        Assert.Equal([1], resume);
        Assert.Equal(0, pacer.PausedCount);
    }

    [Fact]
    public void Already_paused_partition_is_not_reported_again()
    {
        var pacer = new EventTimePartitionPacer(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(10));
        var latest = new Dictionary<int, DateTimeOffset>
        {
            [0] = _t0,
            [1] = _t0.AddSeconds(40),
        };

        Assert.Equal([1], pacer.Decide(latest, 2).Pause);
        Assert.Empty(pacer.Decide(latest, 2).Pause);
        Assert.Equal([1], pacer.PausedPartitions);
    }

    [Fact]
    public void Resume_skew_above_pause_skew_is_rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            new EventTimePartitionPacer(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20)));
    }
}
