using SkiaSharp;

namespace Echo.Texturing.Seams;

// Copy only tiles that can be read by a seam strip or its bilinear edge samples.
// All copies precede writes, including reads from distant atlas islands.
internal sealed class TextureSeamSnapshot
{
    private const int tileSize = 64;
    private readonly int size;
    private readonly int columns;
    private readonly int[] offsets;
    private readonly SKColor[] pixels;

    public TextureSeamSnapshot(ReadOnlySpan<SKColor> source, int size, IReadOnlyList<TextureSeamPair> seams,
        int width, CancellationToken cancellation)
    {
        this.size = size;
        columns = (size + tileSize - 1) / tileSize;
        offsets = new int[columns * columns];
        Array.Fill(offsets, -1);
        foreach (var seam in seams)
        {
            cancellation.ThrowIfCancellationRequested();
            Mark(seam.First, width);
            Mark(seam.Second, width);
        }

        var count = 0;
        for (var tile = 0; tile < offsets.Length; tile++)
        {
            if (offsets[tile] == 0)
            {
                offsets[tile] = count;
                count += TileWidth(tile) * TileHeight(tile);
            }
        }

        pixels = new SKColor[count];
        for (var tile = 0; tile < offsets.Length; tile++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (offsets[tile] < 0)
            {
                continue;
            }

            var left = tile % columns * tileSize;
            var top = tile / columns * tileSize;
            var tileWidth = TileWidth(tile);
            for (var row = 0; row < TileHeight(tile); row++)
            {
                source.Slice((top + row) * size + left, tileWidth)
                    .CopyTo(pixels.AsSpan(offsets[tile] + row * tileWidth, tileWidth));
            }
        }
    }

    internal int CopiedPixelCount => pixels.Length;

    public SKColor this[int index]
    {
        get
        {
            var x = index % size;
            var y = index / size;
            var tile = y / tileSize * columns + x / tileSize;
            var offset = offsets[tile];
            if (offset < 0)
            {
                throw new InvalidOperationException("Seam sampling escaped its immutable snapshot.");
            }

            return pixels[offset + y % tileSize * TileWidth(tile) + x % tileSize];
        }
    }

    private int TileWidth(int tile) => Math.Min(tileSize, size - tile % columns * tileSize);
    private int TileHeight(int tile) => Math.Min(tileSize, size - tile / columns * tileSize);

    private void Mark(TextureSeamTriangle triangle, int width)
    {
        // Strip reads lie within width of the edge. Edge samples lie within
        // .75 pixels, with one extra pixel for bilinear interpolation.
        var padding = Math.Max(2, Math.Min(width, triangle.MaximumBlendWidth) + 2);
        var top = Math.Clamp((int)Math.Floor(Math.Min(triangle.A.Y, triangle.B.Y) - padding), 0, size - 1) / tileSize;
        var bottom = Math.Clamp((int)Math.Ceiling(Math.Max(triangle.A.Y, triangle.B.Y) + padding), 0, size - 1) / tileSize;
        var dy = triangle.B.Y - triangle.A.Y;
        for (var row = top; row <= bottom; row++)
        {
            var first = 0d;
            var last = 1d;
            if (Math.Abs(dy) > 1e-12)
            {
                first = Math.Clamp((row * tileSize - padding - triangle.A.Y) / dy, 0, 1);
                last = Math.Clamp(((row + 1) * tileSize + padding - triangle.A.Y) / dy, 0, 1);
            }

            var x1 = triangle.A.X + (triangle.B.X - triangle.A.X) * first;
            var x2 = triangle.A.X + (triangle.B.X - triangle.A.X) * last;
            var left = Math.Clamp((int)Math.Floor(Math.Min(x1, x2) - padding), 0, size - 1) / tileSize;
            var right = Math.Clamp((int)Math.Ceiling(Math.Max(x1, x2) + padding), 0, size - 1) / tileSize;
            for (var column = left; column <= right; column++)
            {
                offsets[row * columns + column] = 0;
            }
        }
    }
}
