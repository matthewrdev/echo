using System.Diagnostics;
using Echo.Models;

namespace Echo.Mobile;

public sealed class MobileWorkPacing : IWorkPacing, IDisposable
{
    private const int WindowMilliseconds = 200;
    private readonly ManualResetEventSlim resume = new(true);
    private readonly object gate = new();
    private int dutyPercent = 100;
    private long windowStart;

    public int LimitWorkers(int requested)
    {
        return Volatile.Read(ref dutyPercent) < 100 ? 1 : requested;
    }

    public void SetDuty(int percent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(percent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percent, 100);

        lock (gate)
        {
            if (dutyPercent == percent)
            {
                return;
            }

            windowStart = Stopwatch.GetTimestamp();
            if (percent == 0)
            {
                resume.Reset();
            }
            else
            {
                resume.Set();
            }

            Volatile.Write(ref dutyPercent, percent);
        }
    }

    public void Checkpoint(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        while (Volatile.Read(ref dutyPercent) < 100)
        {
            resume.Wait(cancellation);
            int delay;
            lock (gate)
            {
                if (dutyPercent == 0)
                {
                    continue;
                }

                // Share one rest interval across workers, even when a batch overruns its work slice.
                var elapsed = Stopwatch.GetElapsedTime(windowStart).TotalMilliseconds;
                var work = WindowMilliseconds * dutyPercent / 100;
                var working = elapsed >= 0 && elapsed < work;
                if (working || dutyPercent == 100)
                {
                    return;
                }

                if (elapsed < 0)
                {
                    delay = (int)Math.Ceiling(-elapsed);
                }
                else
                {
                    delay = WindowMilliseconds - work;
                    windowStart = Stopwatch.GetTimestamp() + Stopwatch.Frequency * delay / 1000;
                }
            }

            cancellation.WaitHandle.WaitOne(delay);
            cancellation.ThrowIfCancellationRequested();
        }
    }

    public void Dispose()
    {
        resume.Dispose();
    }
}
