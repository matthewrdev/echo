using Echo.Texturing.Charts;
namespace Echo.Texturing.Layout;

internal static class TextureMaskBuilder
{
    public static TextureMask Build(TexturePatch patch, double scale, int cellSize, int gutter,
        int quarterTurns, CancellationToken cancellation)
    {
        var rotated = quarterTurns % 2 != 0;
        var padding = (int)Math.Ceiling((double)gutter / cellSize);
        var width = (int)Math.Ceiling((rotated ? patch.Bounds.Height : patch.Bounds.Width) * scale / cellSize) + 1;
        var height = (int)Math.Ceiling((rotated ? patch.Bounds.Width : patch.Bounds.Height) * scale / cellSize) + 1;
        var paddedWidth = width + padding * 2;
        var paddedHeight = height + padding * 2;
        var raster = new TextureMaskRaster(paddedWidth, paddedHeight);

        Span<TextureCoordinate> points = stackalloc TextureCoordinate[3];
        foreach (var face in patch.Triangles)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var corner = 0; corner < 3; corner++)
            {
                var point = patch.Coordinate(face[corner], quarterTurns);
                points[corner] = new TextureCoordinate(point.X * scale / cellSize, point.Y * scale / cellSize);
            }

            Rasterize(points, raster, width, height, padding);
        }

        // Preserve separate runs on each row: collapsing them to an envelope would
        // lose the very cavities that small islands need to reuse.
        var spans = raster.Spans(cancellation);

        // Wide runs usually reject colliding placements earliest on both backends.
        return new TextureMask(paddedWidth, paddedHeight,
            spans.OrderByDescending(span => span.End - span.Start).ThenBy(span => span.Y).ThenBy(span => span.Start).ToArray(), quarterTurns);
    }

    private static void Rasterize(ReadOnlySpan<TextureCoordinate> points, TextureMaskRaster raster,
        int width, int height, int padding)
    {
        var top = Math.Clamp((int)Math.Floor(Math.Min(points[0].Y, Math.Min(points[1].Y, points[2].Y))), 0, height - 1);
        var bottom = Math.Clamp((int)Math.Floor(Math.Max(points[0].Y, Math.Max(points[1].Y, points[2].Y))), 0, height - 1);
        for (var y = top; y <= bottom; y++)
        {
            var left = double.PositiveInfinity;
            var right = double.NegativeInfinity;
            for (var edge = 0; edge < 3; edge++)
            {
                var a = points[edge];
                var b = points[(edge + 1) % 3];
                if (Math.Max(a.Y, b.Y) < y || Math.Min(a.Y, b.Y) > y + 1)
                {
                    continue;
                }

                var t0 = Math.Abs(b.Y - a.Y) < 1e-12 ? 0 : Math.Clamp((y - a.Y) / (b.Y - a.Y), 0, 1);
                var t1 = Math.Abs(b.Y - a.Y) < 1e-12 ? 1 : Math.Clamp((y + 1 - a.Y) / (b.Y - a.Y), 0, 1);
                var x0 = a.X + (b.X - a.X) * t0;
                var x1 = a.X + (b.X - a.X) * t1;
                left = Math.Min(left, Math.Min(x0, x1));
                right = Math.Max(right, Math.Max(x0, x1));
            }

            if (!double.IsFinite(left))
            {
                continue;
            }

            // Cover every cell touched by a triangle, then dilate in both axes.
            // The chart origin is padding cells in from this mask's origin.
            var start = Math.Clamp((int)Math.Floor(left), 0, width - 1);
            var end = Math.Clamp((int)Math.Floor(right), 0, width - 1) + 1 + padding * 2;
            for (var row = y; row <= y + padding * 2; row++)
            {
                raster.Add(row, start, end);
            }
        }
    }
}
