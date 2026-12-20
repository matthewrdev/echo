namespace Echo.Fusion;

// Nearby rays typically cover a narrow range of signed coordinates.
// Stable counting passes in least-significant order give the same ordering
// as GridSpan.CompareTo. Reuse the batch's column hash as the histogram.
internal static class FusionSpanSort
{
    public static bool TrySort(Span<GridSpan> spans, Span<GridSpan> scratch, Span<int> counts)
    {
        if (spans.IsEmpty)
        {
            return true;
        }

        var first = spans[0];
        var minX = first.X;
        var minY = first.Y;
        var minZ = first.FirstZ;
        var maxX = minX;
        var maxY = minY;
        var maxZ = minZ;
        foreach (ref readonly var span in spans)
        {
            minX = Math.Min(minX, span.X);
            minY = Math.Min(minY, span.Y);
            minZ = Math.Min(minZ, span.FirstZ);
            maxX = Math.Max(maxX, span.X);
            maxY = Math.Max(maxY, span.Y);
            maxZ = Math.Max(maxZ, span.FirstZ);
        }

        var maxRange = Math.Max(maxX - (long)minX, Math.Max(maxY - (long)minY, maxZ - (long)minZ));
        if (maxRange >= Math.Min(spans.Length, counts.Length))
        {
            return false;
        }

        scratch = scratch[..spans.Length];
        var z = counts[..(maxZ - minZ + 1)];
        z.Clear();
        foreach (ref readonly var span in spans)
        {
            z[span.FirstZ - minZ]++;
        }

        Offsets(z);
        foreach (ref readonly var span in spans)
        {
            scratch[z[span.FirstZ - minZ]++] = span;
        }

        var y = counts[..(maxY - minY + 1)];
        y.Clear();
        foreach (ref readonly var span in scratch)
        {
            y[span.Y - minY]++;
        }

        Offsets(y);
        foreach (ref readonly var span in scratch)
        {
            spans[y[span.Y - minY]++] = span;
        }

        var x = counts[..(maxX - minX + 1)];
        x.Clear();
        foreach (ref readonly var span in spans)
        {
            x[span.X - minX]++;
        }

        Offsets(x);
        foreach (ref readonly var span in spans)
        {
            scratch[x[span.X - minX]++] = span;
        }

        return true;
    }

    private static void Offsets(Span<int> counts)
    {
        var offset = 0;
        foreach (ref var count in counts)
        {
            var length = count;
            count = offset;
            offset += length;
        }
    }
}
