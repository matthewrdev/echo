using Echo.Resources;

namespace Echo.Matching;

internal readonly record struct DescriptorBatchPlan(int Rows, long WorkingBytes)
{
    // One group covers 16 x 16 pairs. Each of its 16 reduction lanes writes
    // a float4 and a float2 into separate buffers. Dispatch counts are signed ints.
    public DescriptorBatchPlan(int left, int right, long fixedBytes, long budget,
        long maximumBuffer, int concurrency) : this(0, 0)
    {
        var columns = 1 + (right - 1) / 16;
        var tileRows = 1 + (left - 1) / 16;
        var maxGroups = Math.Min(int.MaxValue / 256, maximumBuffer / 256);
        var maxRows = (int)(maxGroups / columns);
        var rowTooLarge = maxRows <= 0 || columns > int.MaxValue / (16 * 24);
        if (rowTooLarge || fixedBytes > budget)
        {
            return;
        }

        var rowBytes = checked(columns * 16 * 24);
        var share = budget / Math.Max(1, concurrency);
        // Preserve concurrent sessions whenever a single tile row fits per slot.
        var available = share - fixedBytes >= rowBytes ? share : budget;
        var rows = ResourceSizing.Batch(tileRows, available - fixedBytes, rowBytes, maxRows);
        Rows = Math.Min(rows * 16, left);
        WorkingBytes = fixedBytes + (long)rows * rowBytes;
    }
}
