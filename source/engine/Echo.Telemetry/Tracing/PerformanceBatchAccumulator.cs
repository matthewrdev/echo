using System.Numerics;
using Echo.Models;

namespace Echo.Telemetry;

// One accumulator per submitting thread; no shared lock on the dispatch path.
internal sealed class PerformanceBatchAccumulator
{
    public PerformanceBatchAccumulator()
    {
    }

    public PerformanceStatistic Statistic
    {
        get;
    } = new();
    public long[] Histogram
    {
        get;
    } = new long[33];
    public Dictionary<PerformanceMeasurementKey, PerformanceMeasurement> Measurements
    {
        get;
    } = new();

    public void Record(double milliseconds, long items, double gpuMilliseconds, PerformanceStatus status)
    {
        var micros = (ulong)Math.Clamp(Math.Ceiling(milliseconds * 1000), 1, uint.MaxValue);
        var bucket = micros <= 1 ? 0 : BitOperations.Log2(micros - 1) + 1;
        Histogram[bucket]++;
        Statistic.Count++;
        Statistic.FailedCount += status is PerformanceStatus.Failed or PerformanceStatus.Cancelled or PerformanceStatus.Interrupted ? 1 : 0;
        Statistic.ReusedCount += status == PerformanceStatus.Reused ? 1 : 0;
        Statistic.TotalMilliseconds += milliseconds;
        Statistic.MaximumMilliseconds = Math.Max(Statistic.MaximumMilliseconds, milliseconds);
        Statistic.Items += items;
        Statistic.GpuMilliseconds = (Statistic.GpuMilliseconds ?? 0) + gpuMilliseconds;
    }

    public void Measurement(string name, double value, string unit)
    {
        if (!double.IsFinite(value))
        {
            return;
        }

        var key = new PerformanceMeasurementKey(string.Empty, name, unit);
        if (!Measurements.TryGetValue(key, out var measurement))
        {
            measurement = new PerformanceMeasurement { Name = name, Unit = unit };
            Measurements.Add(key, measurement);
        }

        measurement.Minimum = measurement.Count == 0 ? value : Math.Min(measurement.Minimum, value);
        measurement.Maximum = measurement.Count == 0 ? value : Math.Max(measurement.Maximum, value);
        measurement.Count++;
        measurement.Total += value;
    }

    public void Reset()
    {
        Statistic.Count = 0;
        Statistic.FailedCount = 0;
        Statistic.ReusedCount = 0;
        Statistic.TotalMilliseconds = 0;
        Statistic.MaximumMilliseconds = 0;
        Statistic.Items = 0;
        Statistic.GpuMilliseconds = null;
        Array.Clear(Histogram);
        foreach (var measurement in Measurements.Values)
        {
            measurement.Count = 0;
            measurement.Total = 0;
        }
    }
}
