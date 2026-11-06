using System.Diagnostics;
using System.Threading;

namespace VoiSe.Audio;

/// <summary>
/// Allocation-free timing histogram for work performed from a real-time audio
/// callback. Reading a snapshot happens outside the callback and may allocate.
/// </summary>
internal sealed class AudioStageTiming
{
    private const int BucketWidthMicroseconds = 100;
    private const int BucketCount = 401;
    private readonly string _stage;
    private readonly double _deadlineMs;
    private readonly long _deadlineTicks;
    private readonly long[] _buckets = new long[BucketCount];
    private long _sampleCount;
    private long _totalTicks;
    private long _maxTicks;
    private long _deadlineMisses;

    internal AudioStageTiming(string stage, TimeSpan deadline)
    {
        _stage = stage;
        _deadlineMs = deadline.TotalMilliseconds;
        _deadlineTicks = ToStopwatchTicks(deadline);
    }

    internal void ObserveSince(long startedTimestamp) =>
        ObserveTicks(Math.Max(0, Stopwatch.GetTimestamp() - startedTimestamp));

    internal void Observe(TimeSpan elapsed) => ObserveTicks(ToStopwatchTicks(elapsed));

    internal AudioStageTimingSnapshot Snapshot()
    {
        var count = Volatile.Read(ref _sampleCount);
        if (count == 0)
        {
            return new AudioStageTimingSnapshot(_stage, 0, _deadlineMs, 0, 0, 0, 0, 0, 0);
        }

        return new AudioStageTimingSnapshot(
            _stage,
            count,
            _deadlineMs,
            ToMilliseconds(Volatile.Read(ref _totalTicks)) / count,
            PercentileMilliseconds(count, 0.50),
            PercentileMilliseconds(count, 0.95),
            PercentileMilliseconds(count, 0.99),
            ToMilliseconds(Volatile.Read(ref _maxTicks)),
            Volatile.Read(ref _deadlineMisses));
    }

    private void ObserveTicks(long elapsedTicks)
    {
        var microseconds = elapsedTicks <= 0
            ? 0
            : (long)Math.Ceiling(elapsedTicks * 1_000_000d / Stopwatch.Frequency);
        var bucket = (int)Math.Min(BucketCount - 1, microseconds / BucketWidthMicroseconds);
        Interlocked.Increment(ref _buckets[bucket]);
        Interlocked.Increment(ref _sampleCount);
        Interlocked.Add(ref _totalTicks, elapsedTicks);
        if (elapsedTicks > _deadlineTicks) Interlocked.Increment(ref _deadlineMisses);

        var currentMax = Volatile.Read(ref _maxTicks);
        while (elapsedTicks > currentMax)
        {
            var observed = Interlocked.CompareExchange(ref _maxTicks, elapsedTicks, currentMax);
            if (observed == currentMax) break;
            currentMax = observed;
        }
    }

    private double PercentileMilliseconds(long sampleCount, double percentile)
    {
        var target = Math.Max(1, (long)Math.Ceiling(sampleCount * percentile));
        long accumulated = 0;
        for (var index = 0; index < _buckets.Length; index++)
        {
            accumulated += Volatile.Read(ref _buckets[index]);
            if (accumulated >= target)
                return index * BucketWidthMicroseconds / 1000d;
        }

        return (BucketCount - 1) * BucketWidthMicroseconds / 1000d;
    }

    private static long ToStopwatchTicks(TimeSpan elapsed) =>
        Math.Max(0, (long)Math.Round(elapsed.TotalSeconds * Stopwatch.Frequency));

    private static double ToMilliseconds(long stopwatchTicks) =>
        stopwatchTicks * 1000d / Stopwatch.Frequency;
}

public readonly record struct AudioStageTimingSnapshot(
    string Stage,
    long BlockCount,
    double DeadlineMs,
    double MeanMs,
    double P50Ms,
    double P95Ms,
    double P99Ms,
    double MaxMs,
    long DeadlineMisses);
