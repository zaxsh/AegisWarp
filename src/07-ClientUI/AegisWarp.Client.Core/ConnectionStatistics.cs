namespace AegisWarp.Client.Core;

// Proton-RE reference (07-client-ui, Logic.Connection): the session statistics surface keeps
// the service counter as the single source of truth for session totals while smoothing the
// per-second rates so the dashboard graph reads steadily instead of spiking on every poll.
public readonly record struct ConnectionStatistics(
    double RxBytesPerSec,
    double TxBytesPerSec,
    double PeakRxBytesPerSec,
    double PeakTxBytesPerSec,
    ulong SessionRxBytes,
    ulong SessionTxBytes,
    double RttMs,
    double JitterMs,
    double PacketLossPercent,
    TimeSpan SessionDuration,
    bool IsActive)
{
    public static ConnectionStatistics Empty { get; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0, TimeSpan.Zero, false);
}

// Owns every piece of connection telemetry the dashboard renders: smoothed throughput, peak
// rates, session totals, ping/jitter/packet loss and the rolling history used by the graph.
// Deliberately free of UI and IPC dependencies so the numbers can be exercised in unit tests.
public sealed class ConnectionStatisticsTracker
{
    public const int HistoryCapacity = 120;

    private const double RateSmoothingFactor = 0.4;
    private const double MinSampleSeconds = 0.05;
    private const double MaxSampleSeconds = 10.0;
    private const double StaleCounterSeconds = 5.0;
    private const double BitsPerKilobit = 1_000.0;

    private readonly double[] _rxHistory = new double[HistoryCapacity];
    private readonly double[] _txHistory = new double[HistoryCapacity];

    private bool _isActive;
    private DateTime? _startedAtUtc;
    private ulong _sessionRxBytes;
    private ulong _sessionTxBytes;
    private ulong _lastRawRxBytes;
    private ulong _lastRawTxBytes;
    private DateTime? _lastCounterSampleUtc;
    private bool _hasRateSample;
    private double _rxBytesPerSec;
    private double _txBytesPerSec;
    private double _peakRxBytesPerSec;
    private double _peakTxBytesPerSec;
    private double _rttMs;
    private double _jitterMs;
    private double _packetLossPercent;

    public bool IsActive => _isActive;

    public DateTime? StartedAtUtc => _startedAtUtc;

    public ReadOnlySpan<double> RxHistoryKbps => _rxHistory;

    public ReadOnlySpan<double> TxHistoryKbps => _txHistory;

    public void Start(DateTime utc)
    {
        Reset();
        _isActive = true;
        _startedAtUtc = utc;
    }

    public void Stop() => Reset();

    public void Reset()
    {
        _isActive = false;
        _startedAtUtc = null;
        _sessionRxBytes = 0;
        _sessionTxBytes = 0;
        _lastRawRxBytes = 0;
        _lastRawTxBytes = 0;
        _lastCounterSampleUtc = null;
        _hasRateSample = false;
        _rxBytesPerSec = 0;
        _txBytesPerSec = 0;
        _peakRxBytesPerSec = 0;
        _peakTxBytesPerSec = 0;
        _rttMs = 0;
        _jitterMs = 0;
        _packetLossPercent = 0;
        Array.Clear(_rxHistory);
        Array.Clear(_txHistory);
    }

    // Feeds one monotonic counter sample. The delta between consecutive samples is the
    // ground truth for throughput; the smoothed value is what the UI shows and graphs.
    public ConnectionStatistics ApplyCounters(ulong totalRxBytes, ulong totalTxBytes, DateTime utc)
    {
        if (!_isActive)
        {
            Start(utc);
        }

        bool rebased = totalRxBytes < _lastRawRxBytes || totalTxBytes < _lastRawTxBytes;
        DateTime? previousUtc = _lastCounterSampleUtc;

        if (!rebased && previousUtc is { } lastUtc)
        {
            double elapsed = (utc - lastUtc).TotalSeconds;
            if (elapsed <= MinSampleSeconds)
            {
                _sessionRxBytes = totalRxBytes;
                _sessionTxBytes = totalTxBytes;
                return Snapshot(utc);
            }

            if (elapsed >= MaxSampleSeconds)
            {
                _rxBytesPerSec = 0;
                _txBytesPerSec = 0;
                _hasRateSample = false;
                PushHistory(0.0, 0.0);
            }
            else
            {
                double sampleRx = (totalRxBytes - _lastRawRxBytes) / elapsed;
                double sampleTx = (totalTxBytes - _lastRawTxBytes) / elapsed;
                _rxBytesPerSec = _hasRateSample ? Smooth(_rxBytesPerSec, sampleRx) : sampleRx;
                _txBytesPerSec = _hasRateSample ? Smooth(_txBytesPerSec, sampleTx) : sampleTx;
                _hasRateSample = true;
                _peakRxBytesPerSec = Math.Max(_peakRxBytesPerSec, _rxBytesPerSec);
                _peakTxBytesPerSec = Math.Max(_peakTxBytesPerSec, _txBytesPerSec);
                PushHistory(_rxBytesPerSec, _txBytesPerSec);
            }
        }
        else if (rebased)
        {
            // The counter restarted (engine swap or reconnect): rebase quietly instead of
            // reporting a negative burst or folding the new counter into the old totals.
            _hasRateSample = false;
            _rxBytesPerSec = 0;
            _txBytesPerSec = 0;
        }

        _lastRawRxBytes = totalRxBytes;
        _lastRawTxBytes = totalTxBytes;
        _lastCounterSampleUtc = utc;
        _sessionRxBytes = totalRxBytes;
        _sessionTxBytes = totalTxBytes;
        return Snapshot(utc);
    }

    // Latency triple as re-measured by the service telemetry loop. A zero RTT means
    // "no live measurement" and is surfaced as such rather than invented.
    public ConnectionStatistics ApplyMetrics(double rttMs, double jitterMs, double packetLossPercent, DateTime utc)
    {
        _rttMs = Sanitize(rttMs, 0.0, double.MaxValue);
        _jitterMs = Sanitize(jitterMs, 0.0, double.MaxValue);
        _packetLossPercent = Sanitize(packetLossPercent, 0.0, 100.0);
        return Snapshot(utc);
    }

    // Live probe from the health monitor: refreshes ping and packet loss without touching
    // the smoother that owns throughput, so a new RTT never resets the traffic graph.
    public ConnectionStatistics ApplyProbe(double rttMs, double packetLossPercent, DateTime utc)
    {
        _rttMs = Sanitize(rttMs, 0.0, double.MaxValue);
        _packetLossPercent = Sanitize(packetLossPercent, 0.0, 100.0);
        return Snapshot(utc);
    }

    public ConnectionStatistics Snapshot(DateTime utc)
    {
        TimeSpan duration = _startedAtUtc is { } started && utc > started
            ? utc - started
            : TimeSpan.Zero;

        // If the counter stream stalls the last rate would otherwise stay on screen forever;
        // report idle instead of a frozen number.
        bool stale = _lastCounterSampleUtc is { } lastSample
            && (utc - lastSample).TotalSeconds > StaleCounterSeconds;

        return new ConnectionStatistics(
            stale ? 0.0 : _rxBytesPerSec,
            stale ? 0.0 : _txBytesPerSec,
            _peakRxBytesPerSec,
            _peakTxBytesPerSec,
            _sessionRxBytes,
            _sessionTxBytes,
            _rttMs,
            _jitterMs,
            _packetLossPercent,
            duration,
            _isActive);
    }

    private static double Smooth(double previous, double sample)
    {
        double smoothed = (RateSmoothingFactor * sample) + ((1.0 - RateSmoothingFactor) * previous);
        return sample == 0.0 && smoothed < 1.0 ? 0.0 : smoothed;
    }

    private static double Sanitize(double value, double minimum, double maximum) =>
        double.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : 0.0;

    private void PushHistory(double rxBytesPerSec, double txBytesPerSec)
    {
        Array.Copy(_rxHistory, 1, _rxHistory, 0, HistoryCapacity - 1);
        Array.Copy(_txHistory, 1, _txHistory, 0, HistoryCapacity - 1);
        _rxHistory[^1] = rxBytesPerSec * 8.0 / BitsPerKilobit;
        _txHistory[^1] = txBytesPerSec * 8.0 / BitsPerKilobit;
    }
}
