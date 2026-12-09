using SkiaSharp;

namespace Echo.SceneSemantics;

/// <summary>
/// Measures green foliage directly from photograph pixels. The scene model labels whole
/// vegetated slopes as "mountain" and misses ledge plants that are only a few pixels wide
/// at its working resolution; a per-pixel excess-green test is cheap and does not
/// confuse orange or grey stone with foliage.
/// </summary>
public static class VegetationColourIndex
{
    /// <summary>
    /// Returns, for each cell of <paramref name="cellSize"/> × <paramref name="cellSize"/> pixels,
    /// the fraction of pixels whose normalised excess green exceeds the threshold.
    /// </summary>
    public static float[] GreenFraction(ReadOnlySpan<SKColor> pixels, int width, int height, int cellSize)
    {
        var invalid = width <= 0 || height <= 0 || cellSize <= 0 || width % cellSize != 0 || height % cellSize != 0;
        if (invalid || pixels.Length != width * height)
        {
            throw new ArgumentException("Pixels must fill whole cells.", nameof(pixels));
        }

        var columns = width / cellSize;
        var rows = height / cellSize;
        var counts = new int[columns * rows];
        for (var y = 0; y < height; y++)
        {
            var row = y / cellSize * columns;
            for (var x = 0; x < width; x++)
            {
                if (IsGreen(pixels[y * width + x]))
                {
                    counts[row + x / cellSize]++;
                }
            }
        }

        var area = (float)(cellSize * cellSize);
        var result = new float[counts.Length];
        for (var index = 0; index < counts.Length; index++)
        {
            result[index] = counts[index] / area;
        }

        return result;
    }

    public static bool IsGreen(SKColor colour)
    {
        // Normalised excess green (2G - R - B) / (R + G + B). Orange sandstone and grey
        // rock fall below zero; near-black pixels are too noisy to judge.
        const double excessGreenThreshold = .08;
        const int minimumBrightness = 60;
        var total = colour.Red + colour.Green + colour.Blue;
        if (total < minimumBrightness)
        {
            return false;
        }

        var excess = (2.0 * colour.Green - colour.Red - colour.Blue) / total;
        return excess > excessGreenThreshold;
    }

    /// <summary>
    /// Raises vegetation where the photograph is green and removes the same share from rock.
    /// Sky evidence is never overridden: green sky haze must not become vegetation.
    /// </summary>
    public static void Fuse(SemanticProbabilityPlanes planes, ReadOnlySpan<float> green)
    {
        if (green.Length != planes.Vegetation.Length)
        {
            throw new ArgumentException("Expected one green fraction per semantic cell.", nameof(green));
        }

        for (var index = 0; index < green.Length; index++)
        {
            var colourVegetation = green[index] * (1 - planes.Sky[index]);
            var vegetation = Math.Max(planes.Vegetation[index], colourVegetation);
            var rock = planes.Rock[index] * (1 - green[index]);
            planes.Vegetation[index] = vegetation;
            planes.Rock[index] = Math.Min(rock, Math.Max(0, 1 - vegetation));
        }
    }
}
