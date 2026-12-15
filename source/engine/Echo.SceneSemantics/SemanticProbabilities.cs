using Echo.Models;

namespace Echo.SceneSemantics;

public static class SemanticProbabilities
{
    /// <summary>Applies stable softmax to class-major ADE20K logits and aggregates semantic probabilities into bytes.</summary>
    public static SemanticMap Decode(string imageId, int width, int height, ReadOnlySpan<float> logits)
    {
        var count = checked(width * height);
        if (width <= 0 || height <= 0 || logits.Length != count * 150)
        {
            throw new ArgumentException("Invalid ADE20K logits.", nameof(logits));
        }

        var map = new SemanticMap { ImageId = imageId, Width = width, Height = height, Vegetation = new byte[count], Rock = new byte[count], Sky = new byte[count] };
        DecodeInto(map, logits);
        return map;
    }

    internal static void DecodeInto(SemanticMap map, ReadOnlySpan<float> logits)
    {
        var count = map.Vegetation.Length;
        const int blockSize = 256;
        Span<float> maxima = stackalloc float[blockSize];
        Span<double> totals = stackalloc double[blockSize];
        Span<double> vegetation = stackalloc double[blockSize];
        Span<double> rock = stackalloc double[blockSize];
        for (var first = 0; first < count; first += blockSize)
        {
            var length = Math.Min(blockSize, count - first);
            maxima.Fill(float.NegativeInfinity);
            totals.Clear();
            vegetation.Clear();
            rock.Clear();
            // Read contiguous class slices while retaining the original label
            // order and double-precision accumulation for each individual pixel.
            for (var label = 0; label < 150; label++)
            {
                var values = logits.Slice(label * count + first, length);
                for (var pixel = 0; pixel < length; pixel++)
                {
                    maxima[pixel] = Math.Max(maxima[pixel], values[pixel]);
                }
            }

            for (var label = 0; label < 150; label++)
            {
                var values = logits.Slice(label * count + first, length);
                // Tree, grass, plant, field, flower and palm. "Mountain" stays rock for cliff
                // recovery; photographed green later removes it from vegetated slopes.
                var isVegetation = label is 4 or 9 or 17 or 29 or 66 or 72;
                var isRock = label is 16 or 34;
                for (var pixel = 0; pixel < length; pixel++)
                {
                    var probability = Math.Exp(values[pixel] - maxima[pixel]);
                    totals[pixel] += probability;
                    if (isVegetation)
                    {
                        vegetation[pixel] += probability;
                    }

                    if (isRock)
                    {
                        rock[pixel] += probability;
                    }
                }
            }

            for (var pixel = 0; pixel < length; pixel++)
            {
                var total = totals[pixel];
                var destination = first + pixel;
                if (double.IsFinite(total) && total > 0)
                {
                    map.Vegetation[destination] = (byte)Math.Round(255 * vegetation[pixel] / total);
                    map.Rock[destination] = (byte)Math.Round(255 * rock[pixel] / total);
                    map.Sky[destination] = (byte)Math.Round(255 * Math.Exp(logits[2 * count + destination] - maxima[pixel]) / total);
                }
                else
                {
                    map.Vegetation[destination] = 0;
                    map.Rock[destination] = 0;
                    map.Sky[destination] = 0;
                }
            }
        }
    }

    /// <summary>Bilinearly samples a probability plane; null outside the photograph.</summary>
    public static double? Sample(SemanticMap map, IReadOnlyList<byte> probabilities, double u, double v)
    {
        return TrySample(map, probabilities, null, u, v, out var value, out _) ? value : null;
    }

    public static bool TrySampleMaterials(SemanticMap map, double u, double v, out double vegetation, out double rock)
    {
        return TrySample(map, map.VegetationSamples, map.RockSamples, u, v, out vegetation, out rock);
    }

    private static bool TrySample(SemanticMap map, IReadOnlyList<byte> first, IReadOnlyList<byte>? second,
        double u, double v, out double value, out double other)
    {
        var inside = double.IsFinite(u) && double.IsFinite(v) && u >= 0 && v >= 0 && u < 1 && v < 1;
        if (!inside || map.Width <= 0 || map.Height <= 0)
        {
            value = 0;
            other = 0;
            return false;
        }

        var x = Math.Clamp(u * map.Width - .5, 0, map.Width - 1);
        var y = Math.Clamp(v * map.Height - .5, 0, map.Height - 1);
        var left = Math.Min((int)x, Math.Max(0, map.Width - 2));
        var top = Math.Min((int)y, Math.Max(0, map.Height - 2));
        var right = Math.Min(left + 1, map.Width - 1);
        var bottom = Math.Min(top + 1, map.Height - 1);
        var fx = x - left;
        var fy = y - top;
        var a = top * map.Width + left;
        var b = top * map.Width + right;
        var c = bottom * map.Width + left;
        var d = bottom * map.Width + right;
        var dx = 1 - fx;
        var dy = 1 - fy;
        value = Interpolate(first);
        other = second == null ? 0 : Interpolate(second);
        return true;

        double Interpolate(IReadOnlyList<byte> plane)
        {
            if (plane is byte[] bytes)
            {
                return Blend(bytes[a], bytes[b], bytes[c], bytes[d]);
            }

            return Blend(plane[a], plane[b], plane[c], plane[d]);
        }

        double Blend(byte upperLeft, byte upperRight, byte lowerLeft, byte lowerRight)
        {
            var upper = upperLeft * dx + upperRight * fx;
            var lower = lowerLeft * dx + lowerRight * fx;
            return (upper * dy + lower * fy) / 255;
        }
    }

    public static double ConservativeSample(SemanticMap map, IReadOnlyList<byte> probabilities, double u, double v)
    {
        var x = (int)Math.Floor(u * map.Width - .5);
        var y = (int)Math.Floor(v * map.Height - .5);
        var outside = !double.IsFinite(u) || !double.IsFinite(v)
            || x < 0 || y < 0 || x + 1 >= map.Width || y + 1 >= map.Height;
        if (outside)
        {
            return 0;
        }

        var first = y * map.Width + x;
        return Math.Min(Math.Min(probabilities[first], probabilities[first + 1]),
            Math.Min(probabilities[first + map.Width], probabilities[first + map.Width + 1])) / 255.0;
    }
}
