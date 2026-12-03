using AegisWarp.Client.Core;
using Xunit;

namespace AegisWarp.Client.Tests;

public sealed class ConnectionStatisticsTrackerTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Start_OpensSessionWithZeroedCounters()
    {
        var tracker = new ConnectionStatisticsTracker();

        tracker.Start(T0);
        ConnectionStatistics stats = tracker.Snapshot(T0.AddSeconds(30));

        Assert.True(stats.IsActive);
        Assert.Equal(TimeSpan.FromSeconds(30), stats.SessionDuration);
        Assert.Equal(0UL, stats.SessionRxBytes);
        Assert.Equal(0UL, stats.SessionTxBytes);
        Assert.Equal(0.0, stats.RxBytesPerSec);
        Assert.Equal<DateTime?>(T0, tracker.StartedAtUtc);
    }

    [Fact]
    public void ApplyCounters_TakesTotalsVerbatimFromTheCounter()
    {
        var tracker = new ConnectionStatisticsTracker();

        ConnectionStatistics stats = tracker.ApplyCounters(4096, 2048, T0);

        Assert.Equal(4096UL, stats.SessionRxBytes);
        Assert.Equal(2048UL, stats.SessionTxBytes);
        Assert.True(tracker.IsActive);
    }

    [Fact]
    public void ApplyCounters_SmoothsRateBetweenSamples()
    {
        var tracker = new ConnectionStatisticsTracker();
        tracker.Start(T0);

        tracker.ApplyCounters(0, 0, T0);
        ConnectionStatistics steady = tracker.ApplyCounters(102_400, 51_200, T0.AddSeconds(1));
        Assert.Equal(102_400.0, steady.RxBytesPerSec, 3);
        Assert.Equal(51_200.0, steady.TxBytesPerSec, 3);

        // No new bytes on the next tick: the EWMA decays towards zero instead of snapping,
        // which is what keeps the graph readable between polls.
        ConnectionStatistics idle = tracker.ApplyCounters(102_400, 51_200, T0.AddSeconds(2));
        Assert.Equal(61_440.0, idle.RxBytesPerSec, 3);
        Assert.Equal(30_720.0, idle.TxBytesPerSec, 3);
        Assert.Equal(102_400.0, idle.PeakRxBytesPerSec, 3);
    }

    [Fact]
    public void ApplyCounters_RebasesWhenTheCounterRestarts()
    {
        var tracker = new ConnectionStatisticsTracker();
        tracker.Start(T0);
        tracker.ApplyCounters(0, 0, T0);
        tracker.ApplyCounters(100_000, 50_000, T0.AddSeconds(1));

        ConnectionStatistics rebased = tracker.ApplyCounters(1_024, 512, T0.AddSeconds(2));

        Assert.Equal(1_024UL, rebased.SessionRxBytes);
        Assert.Equal(0.0, rebased.RxBytesPerSec, 3);
        Assert.Equal(0.0, rebased.TxBytesPerSec, 3);
    }

    [Fact]
    public void ApplyMetrics_TracksPingJitterAndLoss()
    {
        var tracker = new ConnectionStatisticsTracker();
        tracker.Start(T0);

        ConnectionStatistics stats = tracker.ApplyMetrics(38.5, 2.25, 1.5, T0.AddSeconds(1));

        Assert.Equal(38.5, stats.RttMs, 3);
        Assert.Equal(2.25, stats.JitterMs, 3);
        Assert.Equal(1.5, stats.PacketLossPercent, 3);
    }

    [Fact]
    public void ApplyMetrics_ClampsOutOfRangeValues()
    {
        var tracker = new ConnectionStatisticsTracker();

        ConnectionStatistics stats = tracker.ApplyMetrics(0, -4, 250, T0);

        Assert.Equal(0.0, stats.RttMs);
        Assert.Equal(0.0, stats.JitterMs);
        Assert.Equal(100.0, stats.PacketLossPercent);
    }

    [Fact]
    public void ApplyProbe_UpdatesPingWithoutWipingJitter()
    {
        var tracker = new ConnectionStatisticsTracker();
        tracker.ApplyMetrics(40, 3.5, 0.5, T0);

        ConnectionStatistics stats = tracker.ApplyProbe(22, 2.0, T0.AddSeconds(5));

        Assert.Equal(22.0, stats.RttMs);
        Assert.Equal(3.5, stats.JitterMs, 3);
        Assert.Equal(2.0, stats.PacketLossPercent, 3);
    }

    [Fact]
    public void History_KeepsTheLatestSamplesAtFixedCapacity()
    {
        var tracker = new ConnectionStatisticsTracker();
        tracker.Start(T0);

        ulong total = 0;
        for (int i = 1; i <= ConnectionStatisticsTracker.HistoryCapacity + 10; i++)
        {
            total += (ulong)(i * 1024);
            tracker.ApplyCounters(total, total, T0.AddSeconds(i));
        }

        ReadOnlySpan<double> rx = tracker.RxHistoryKbps;
        Assert.Equal(ConnectionStatisticsTracker.HistoryCapacity, rx.Length);
        ConnectionStatistics latest = tracker.Snapshot(T0.AddSeconds(ConnectionStatisticsTracker.HistoryCapacity + 10));
        Assert.Equal(1052.672, rx[^1], 3);
        Assert.Equal(latest.RxBytesPerSec * 8.0 / 1_000.0, rx[^1], 6);
        Assert.True(rx[0] < rx[^1]);
    }

    [Fact]
    public void ApplyCounters_ResetsRateToZeroAfterLongGap()
    {
        var tracker = new ConnectionStatisticsTracker();
        tracker.Start(T0);
        tracker.ApplyCounters(0, 0, T0);
        tracker.ApplyCounters(100_000, 20_000, T0.AddSeconds(1));

        // Gap >= MaxSampleSeconds (10 s) must reset rate to 0 instead of reporting a stale spike.
        ConnectionStatistics afterGap = tracker.ApplyCounters(200_000, 40_000, T0.AddSeconds(15));

        Assert.Equal(0.0, afterGap.RxBytesPerSec, 3);
        Assert.Equal(0.0, afterGap.TxBytesPerSec, 3);
        Assert.Equal(200_000UL, afterGap.SessionRxBytes);
        Assert.Equal(40_000UL, afterGap.SessionTxBytes);
    }

    [Fact]
    public void ApplyCounters_IgnoresSubThresholdDuplicateTimestampWithoutDroppingDelta()
    {
        var tracker = new ConnectionStatisticsTracker();
        tracker.Start(T0);
        tracker.ApplyCounters(0, 0, T0);

        // Rapid duplicate sample within <= 50 ms updates totals without discarding the upcoming 1s delta.
        tracker.ApplyCounters(1_024, 512, T0.AddMilliseconds(10));
        ConnectionStatistics oneSecond = tracker.ApplyCounters(102_400, 51_200, T0.AddSeconds(1));

        Assert.Equal(102_400.0, oneSecond.RxBytesPerSec, 3);
        Assert.Equal(51_200.0, oneSecond.TxBytesPerSec, 3);
    }

    [Fact]
    public void ApplyCounters_IdleDecayConvergesToZero()
    {
        var tracker = new ConnectionStatisticsTracker();
        tracker.Start(T0);
        tracker.ApplyCounters(0, 0, T0);
        tracker.ApplyCounters(1_000, 500, T0.AddSeconds(1));

        ConnectionStatistics current = tracker.Snapshot(T0.AddSeconds(1));
        for (int s = 2; s <= 25; s++)
        {
            current = tracker.ApplyCounters(1_000, 500, T0.AddSeconds(s));
        }

        Assert.Equal(0.0, current.RxBytesPerSec);
        Assert.Equal(0.0, current.TxBytesPerSec);
    }

    [Fact]
    public void Snapshot_ReportsIdleWhenTheCounterStreamStalls()
    {
        var tracker = new ConnectionStatisticsTracker();
        tracker.Start(T0);
        tracker.ApplyCounters(0, 0, T0);
        tracker.ApplyCounters(204_800, 0, T0.AddSeconds(1));

        ConnectionStatistics stalled = tracker.Snapshot(T0.AddSeconds(7));

        Assert.Equal(0.0, stalled.RxBytesPerSec);

        // The peak is session history, so it survives the idle window.
        Assert.Equal(204_800.0, stalled.PeakRxBytesPerSec, 3);
    }

    [Fact]
    public void Stop_ResetsSessionStateAndHistory()
    {
        var tracker = new ConnectionStatisticsTracker();
        tracker.Start(T0);
        tracker.ApplyCounters(0, 0, T0);
        tracker.ApplyCounters(51_200, 51_200, T0.AddSeconds(1));
        tracker.ApplyMetrics(30, 1.5, 0, T0.AddSeconds(2));

        tracker.Stop();
        ConnectionStatistics stats = tracker.Snapshot(T0.AddSeconds(3));

        Assert.False(stats.IsActive);
        Assert.Equal(0UL, stats.SessionRxBytes);
        Assert.Equal(0.0, stats.RxBytesPerSec);
        Assert.Equal(0.0, stats.RttMs);
        Assert.Equal(TimeSpan.Zero, stats.SessionDuration);
        Assert.Equal(0.0, tracker.RxHistoryKbps[^1]);
        Assert.Null(tracker.StartedAtUtc);
    }
}
