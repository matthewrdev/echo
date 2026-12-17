using System.Buffers;
using System.Runtime.InteropServices;
using Echo.Geometry;
using Echo.Texturing.Charts;
using SkiaSharp;

namespace Echo.Texturing.Rasterization;

// Each row has one owner. Bins retain triangle insertion order, including
// overlapping subpixel coverage and the integer rounding after every face.
internal sealed class TextureRowBatch : IDisposable
{
    private const int Capacity = 2048;
    private const int Rows = 32;
    private readonly TextureCoordinate[] coordinates = ArrayPool<TextureCoordinate>.Shared.Rent(Capacity * 3);
    private readonly V3[] projections = ArrayPool<V3>.Shared.Rent(Capacity * 3);
    private readonly V3[] offsets = ArrayPool<V3>.Shared.Rent(Capacity * 3);
    private readonly List<int>?[] bins;
    private readonly List<int> active = [];
    private readonly ParallelOptions options;
    private readonly int size;
    private int count;

    public TextureRowBatch(int size, int workers, CancellationToken cancellation)
    {
        this.size = size;
        bins = new List<int>?[(size + Rows - 1) / Rows];
        options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellation };
    }

    public bool Full => count == Capacity;

    public void Add(ReadOnlySpan<TextureCoordinate> uv, ReadOnlySpan<V3> projected, ReadOnlySpan<V3> corrections)
    {
        var start = count++ * 3;
        uv.CopyTo(coordinates.AsSpan(start));
        projected.CopyTo(projections.AsSpan(start));
        corrections.CopyTo(offsets.AsSpan(start));
        var first = Math.Max(0, (int)Math.Floor(Math.Min(uv[0].Y, Math.Min(uv[1].Y, uv[2].Y)) * size));
        var last = Math.Min(size - 1, (int)Math.Ceiling(Math.Max(uv[0].Y, Math.Max(uv[1].Y, uv[2].Y)) * size));
        for (var bin = first / Rows; bin <= last / Rows; bin++)
        {
            var entries = bins[bin] ??= [];
            if (entries.Count == 0)
            {
                active.Add(bin);
            }

            entries.Add(start);
        }
    }

    public long Flush(SKBitmap atlas, SKBitmap photograph, bool swap, TextureSkyGuard? guard)
    {
        var width = photograph.Width;
        var height = photograph.Height;
        long painted = 0;
        void Paint(int index)
        {
            var bin = active[index];
            var entries = bins[bin]!;
            var target = MemoryMarshal.Cast<byte, SKColor>(atlas.GetPixelSpan());
            var source = MemoryMarshal.Cast<byte, SKColor>(photograph.GetPixelSpan());
            long covered = 0;
            foreach (var start in entries)
            {
                covered += TextureTriangleRasterizer.PaintTriangle(target, size, source, width, height,
                    coordinates.AsSpan(start, 3), projections.AsSpan(start, 3), offsets.AsSpan(start, 3),
                    swap, skyGuard: guard, firstRow: bin * Rows, lastRow: (bin + 1) * Rows - 1);
            }

            entries.Clear();
            Interlocked.Add(ref painted, covered);
        }

        if (active.Count > 1)
        {
            Parallel.For(0, active.Count, options, Paint);
        }
        else if (active.Count == 1)
        {
            Paint(0);
        }

        GC.KeepAlive(photograph);
        GC.KeepAlive(atlas);
        active.Clear();
        count = 0;
        return painted;
    }

    public void Dispose()
    {
        ArrayPool<TextureCoordinate>.Shared.Return(coordinates);
        ArrayPool<V3>.Shared.Return(projections);
        ArrayPool<V3>.Shared.Return(offsets);
    }
}
