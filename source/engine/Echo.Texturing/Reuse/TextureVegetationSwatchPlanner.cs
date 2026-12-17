using Echo.Texturing.Layout;
using SkiaSharp;

namespace Echo.Texturing.Reuse;

/// <summary>
/// Groups vegetation islands by colour and lets each group share one photographed swatch. Foliage
/// keeps an approximate appearance while its unique pixels, and the gutters around thousands of
/// small islands, return to the rock surfaces.
/// </summary>
internal static class TextureVegetationSwatchPlanner
{
    public static List<TextureReuseGroup> Group(SKBitmap bitmap, TextureLayout layout, ISet<int> excluded,
        CancellationToken cancellation)
    {
        const int maximumGroups = 12;
        const int minimumIslands = 2;
        using var atlas = new AtlasPixelReader(bitmap);
        var islands = new List<TextureVegetationIsland>();
        for (var index = 0; index < layout.Patches.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var patch = layout.Patches[index];
            if (patch.Vegetation != true || excluded.Contains(index))
            {
                continue;
            }

            var island = Measure(atlas, patch, index, layout.TexelsPerWorldUnit, cancellation);
            if (island != null)
            {
                islands.Add(island);
            }
        }

        if (islands.Count < minimumIslands)
        {
            return [];
        }

        var clusters = Cluster(islands, Math.Min(maximumGroups, islands.Count), cancellation);
        var groups = new List<TextureReuseGroup>();
        foreach (var cluster in clusters)
        {
            var source = cluster.MaxBy(island => island.SquareSide);
            if (source == null || cluster.Count < minimumIslands || source.SquareSide < 8)
            {
                continue;
            }

            var group = new TextureReuseGroup(Capture(atlas, source)) { Vegetation = true };
            group.Islands.AddRange(cluster.Select(island => island.Index).Order());
            groups.Add(group);
        }

        return groups;
    }

    private static TextureVegetationIsland? Measure(AtlasPixelReader atlas, TexturePatch patch, int index, double scale,
        CancellationToken cancellation)
    {
        var mask = TextureMaskBuilder.Build(patch, scale, 1, 0, patch.QuarterTurns, cancellation);
        var originX = (int)Math.Floor(patch.AtlasBounds.Left);
        var originY = (int)Math.Floor(patch.AtlasBounds.Top);
        long red = 0;
        long green = 0;
        long blue = 0;
        var samples = 0;
        foreach (var span in mask.Spans)
        {
            var y = originY + span.Y;
            if (y < 0 || y >= atlas.Height)
            {
                continue;
            }

            for (var column = span.Start; column < span.End; column++)
            {
                var x = originX + column;
                if (x < 0 || x >= atlas.Width)
                {
                    continue;
                }

                var pixel = atlas.GetPixel(x, y);
                red += pixel.Red;
                green += pixel.Green;
                blue += pixel.Blue;
                samples++;
            }
        }

        if (samples == 0)
        {
            return null;
        }

        var square = LargestSquare(mask, originX, originY, atlas.Width, atlas.Height, cancellation);
        var mean = new SKColor((byte)(red / samples), (byte)(green / samples), (byte)(blue / samples));
        return new TextureVegetationIsland(index, mean, square.Side, originX + square.Left, originY + square.Top);
    }

    // Largest axis-aligned square of footprint pixels, inset by one pixel so bilinear samples stay inside.
    private static TextureVegetationSquare LargestSquare(TextureMask mask, int originX, int originY, int atlasWidth,
        int atlasHeight, CancellationToken cancellation)
    {
        const int maximumSide = 256;
        var width = mask.Width;
        var height = mask.Height;
        var sides = new int[width];
        var filled = new bool[width];
        var spans = mask.Spans.OrderBy(span => span.Y).ThenBy(span => span.Start).ToArray();
        var nextSpan = 0;
        var best = new TextureVegetationSquare(0, 0, 0);
        for (var y = 0; y < height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            filled.AsSpan().Clear();
            while (nextSpan < spans.Length && spans[nextSpan].Y == y)
            {
                var span = spans[nextSpan++];
                if (originY + y >= 0 && originY + y < atlasHeight)
                {
                    var first = Math.Max(span.Start, -originX);
                    var last = Math.Min(span.End, atlasWidth - originX);
                    if (last > first)
                    {
                        filled.AsSpan(first, last - first).Fill(true);
                    }
                }
            }

            var diagonal = 0;
            for (var x = 0; x < width; x++)
            {
                var above = sides[x];
                if (!filled[x])
                {
                    sides[x] = 0;
                    diagonal = above;
                    continue;
                }

                var side = x == 0 || y == 0 ? 1
                    : 1 + Math.Min(sides[x - 1], Math.Min(above, diagonal));
                sides[x] = side;
                diagonal = above;
                var inset = Math.Min(maximumSide, side - 2);
                if (inset > best.Side)
                {
                    best = new TextureVegetationSquare(x - side + 2, y - side + 2, inset);
                }
            }
        }

        return best;
    }

    // Deterministic k-means over island colours, seeded at luminance quantiles.
    private static List<List<TextureVegetationIsland>> Cluster(List<TextureVegetationIsland> islands, int count,
        CancellationToken cancellation)
    {
        const int iterations = 12;
        var sorted = islands.OrderBy(island => Luminance(island.Mean)).ToArray();
        var centres = new double[count][];
        for (var cluster = 0; cluster < count; cluster++)
        {
            var colour = sorted[(int)((cluster + .5) * sorted.Length / count)].Mean;
            centres[cluster] = [colour.Red, colour.Green, colour.Blue];
        }

        var assignment = new int[islands.Count];
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var index = 0; index < islands.Count; index++)
            {
                assignment[index] = Nearest(centres, islands[index].Mean);
            }

            var sums = new double[count, 4];
            for (var index = 0; index < islands.Count; index++)
            {
                var colour = islands[index].Mean;
                sums[assignment[index], 0] += colour.Red;
                sums[assignment[index], 1] += colour.Green;
                sums[assignment[index], 2] += colour.Blue;
                sums[assignment[index], 3]++;
            }

            for (var cluster = 0; cluster < count; cluster++)
            {
                if (sums[cluster, 3] > 0)
                {
                    centres[cluster] = [sums[cluster, 0] / sums[cluster, 3], sums[cluster, 1] / sums[cluster, 3],
                        sums[cluster, 2] / sums[cluster, 3]];
                }
            }
        }

        var clusters = Enumerable.Range(0, count).Select(_ => new List<TextureVegetationIsland>()).ToList();
        for (var index = 0; index < islands.Count; index++)
        {
            clusters[assignment[index]].Add(islands[index]);
        }

        return clusters;
    }

    private static int Nearest(double[][] centres, SKColor colour)
    {
        var best = 0;
        var bestDistance = double.PositiveInfinity;
        for (var cluster = 0; cluster < centres.Length; cluster++)
        {
            var red = centres[cluster][0] - colour.Red;
            var green = centres[cluster][1] - colour.Green;
            var blue = centres[cluster][2] - colour.Blue;
            var distance = red * red + green * green + blue * blue;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = cluster;
            }
        }

        return best;
    }

    private static double Luminance(SKColor colour) => .2126 * colour.Red + .7152 * colour.Green + .0722 * colour.Blue;

    private static TextureIslandPattern Capture(AtlasPixelReader atlas, TextureVegetationIsland source)
    {
        var side = source.SquareSide;
        var pixels = new SKColor[side * side];
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                pixels[y * side + x] = atlas.GetPixel(source.SquareLeft + x, source.SquareTop + y);
            }
        }

        return new TextureIslandPattern(pixels, side, side, 0, 0, side - 1, side - 1);
    }
}
