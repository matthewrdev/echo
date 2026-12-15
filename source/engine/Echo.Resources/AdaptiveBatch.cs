namespace Echo.Resources;

/// <summary>Adjusts the next submission only. Capacity remains bounded by the caller's reservation.</summary>
public sealed class AdaptiveBatch
{
    private readonly int maximum;
    private readonly int minimum;
    private readonly double targetMilliseconds;
    private double previousRate;

    public AdaptiveBatch(int capacity, int initial, double targetMilliseconds = 100)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(initial);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetMilliseconds);
        maximum = capacity;
        minimum = Math.Min(1024, capacity);
        Size = Math.Clamp(initial, minimum, capacity);
        this.targetMilliseconds = targetMilliseconds;
    }

    public int Size
    {
        get; private set;
    }

    public void Observe(int completed, TimeSpan elapsed, bool pressure)
    {
        if (pressure)
        {
            Size = Math.Max(minimum, Size / 2);
            previousRate = 0;
            return;
        }

        if (completed < Size || elapsed <= TimeSpan.Zero)
        {
            return;
        }

        var rate = completed / elapsed.TotalMilliseconds;
        if (elapsed.TotalMilliseconds > targetMilliseconds * 2)
        {
            Size = Math.Max(minimum, Size / 2);
        }
        else if (elapsed.TotalMilliseconds < targetMilliseconds && rate >= previousRate * .85)
        {
            Size = (int)Math.Min(maximum, Size * 2L);
        }

        previousRate = rate;
    }
}
