using Echo.Geometry;
using Echo.Texturing.Charts;
using SkiaSharp;

namespace Echo.Texturing.Rasterization;

internal static class TextureTriangleRasterizer
{
    internal static long PaintTriangle(Span<SKColor> target, int size, ReadOnlySpan<SKColor> source, int width, int height,
        ReadOnlySpan<TextureCoordinate> uv, ReadOnlySpan<V3> projected, ReadOnlySpan<V3> corrections,
        bool swapRedBlue, ReadOnlySpan<V3> fill = default, TextureSkyGuard? skyGuard = null, int firstRow = 0, int lastRow = int.MaxValue)
    {
        var x0 = uv[0].X * size;
        var y0 = uv[0].Y * size;
        var x1 = uv[1].X * size;
        var y1 = uv[1].Y * size;
        var x2 = uv[2].X * size;
        var y2 = uv[2].Y * size;
        var determinant = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2);
        if (Math.Abs(determinant) < 1e-10)
        {
            return 0;
        }

        var left = Math.Max(0, (int)Math.Floor(Math.Min(x0, Math.Min(x1, x2))));
        var right = Math.Min(size - 1, (int)Math.Ceiling(Math.Max(x0, Math.Max(x1, x2))));
        var top = Math.Max(firstRow, (int)Math.Floor(Math.Min(y0, Math.Min(y1, y2))));
        var bottom = Math.Min(Math.Min(lastRow, size - 1), (int)Math.Ceiling(Math.Max(y0, Math.Max(y1, y2))));
        long painted = 0;
        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                var red = 0;
                var green = 0;
                var blue = 0;
                var coverage = 0;
                // Integrate the footprint when a texel spans several source
                // pixels. Keep coverage weights in sync with 06Texture.metal.
                for (var sampleY = 0; sampleY < 4; sampleY++)
                {
                    for (var sampleX = 0; sampleX < 4; sampleX++)
                    {
                        var px = x + .125 + sampleX * .25;
                        var py = y + .125 + sampleY * .25;
                        var a = ((y1 - y2) * (px - x2) + (x2 - x1) * (py - y2)) / determinant;
                        var b = ((y2 - y0) * (px - x2) + (x0 - x2) * (py - y2)) / determinant;
                        var c = 1 - a - b;
                        var outside = a < -1e-7 || b < -1e-7 || c < -1e-7;
                        if (outside)
                        {
                            continue;
                        }

                        if (fill.Length == 3)
                        {
                            var colour = fill[0] * a + fill[1] * b + fill[2] * c;
                            red += (int)Math.Clamp(colour.X, 0, 255);
                            green += (int)Math.Clamp(colour.Y, 0, 255);
                            blue += (int)Math.Clamp(colour.Z, 0, 255);
                        }
                        else
                        {
                            var depth = a * projected[0].Z + b * projected[1].Z + c * projected[2].Z;
                            var sx = (a * projected[0].X * projected[0].Z + b * projected[1].X * projected[1].Z + c * projected[2].X * projected[2].Z) / depth;
                            var sy = (a * projected[0].Y * projected[0].Z + b * projected[1].Y * projected[1].Z + c * projected[2].Y * projected[2].Z) / depth;
                            if (skyGuard != null && !skyGuard.TryAdjust(ref sx, ref sy))
                            {
                                continue;
                            }

                            var colour = TextureSampling.Bilinear(source, width, height, sx, sy);
                            var correction = corrections[0] * a + corrections[1] * b + corrections[2] * c;
                            red += (int)Math.Clamp((swapRedBlue ? colour.Blue : colour.Red) + correction.X, 0, 255);
                            green += (int)Math.Clamp(colour.Green + correction.Y, 0, 255);
                            blue += (int)Math.Clamp((swapRedBlue ? colour.Red : colour.Blue) + correction.Z, 0, 255);
                        }

                        coverage++;
                    }
                }

                if (coverage == 0)
                {
                    continue;
                }

                var index = y * size + x;
                var previous = target[index];
                if (previous.Alpha == 0)
                {
                    painted++;
                }

                var total = previous.Alpha + coverage;
                target[index] = new SKColor((byte)((red + previous.Red * previous.Alpha) / total),
                    (byte)((green + previous.Green * previous.Alpha) / total),
                    (byte)((blue + previous.Blue * previous.Alpha) / total), (byte)Math.Min(255, total));
            }
        }

        return painted;
    }
}
