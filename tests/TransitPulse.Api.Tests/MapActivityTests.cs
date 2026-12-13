using Microsoft.Extensions.Time.Testing;
using TransitPulse.Api.Map;

namespace TransitPulse.Api.Tests;

public sealed class MapActivityTests
{
    [Fact]
    public void Reports_completed_seconds_in_order_including_idle_time()
    {
        var clock = new FakeTimeProvider();
        var activity = new MapActivity(clock);
        activity.Record(4);
        activity.Record(2);
        Assert.Empty(activity.Read(1).ChangesPerSecond);
        clock.Advance(TimeSpan.FromSeconds(2));
        activity.Record(0, failed: true);
        activity.Record(3);
        clock.Advance(TimeSpan.FromSeconds(1));

        var snapshot = activity.Read(2);
        Assert.Equal(2, snapshot.Subscriptions);
        Assert.Equal([6L, 0, 3], snapshot.ChangesPerSecond);
        Assert.Equal(1, snapshot.TickErrors);
    }

    [Fact]
    public void Slot_reuse_and_long_idle_periods_discard_expired_counts()
    {
        var clock = new FakeTimeProvider();
        var activity = new MapActivity(clock);
        activity.Record(5, failed: true);
        clock.Advance(TimeSpan.FromSeconds(60));
        activity.Record(3);
        Assert.Equal(5, activity.Read(0).ChangesPerSecond[0]);
        clock.Advance(TimeSpan.FromSeconds(1));
        activity.Record(7);
        clock.Advance(TimeSpan.FromSeconds(1));
        var snapshot = activity.Read(0);
        Assert.Equal(60, snapshot.ChangesPerSecond.Length);
        Assert.Equal(10, snapshot.ChangesPerSecond.Sum());
        Assert.Equal(0, snapshot.TickErrors);
        clock.Advance(TimeSpan.FromMinutes(3));
        Assert.All(activity.Read(0).ChangesPerSecond, count => Assert.Equal(0, count));
    }
}
