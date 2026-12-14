using Echo.Models;

namespace Echo.SceneSemantics;

/// <summary>
/// Blends overlapping tile probabilities into one photograph map. Tile edges inside the
/// photograph are feathered so a class change at a tile border does not leave a seam.
/// </summary>
public sealed class SemanticTileAccumulator
{
    private const int FeatherCells = 8;

    private readonly int width;
    private readonly int height;
    private readonly float[] vegetation;
    private readonly float[] rock;
    private readonly float[] sky;
    private readonly float[] weights;

    public SemanticTileAccumulator(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Map dimensions must be positive.");
        }

        this.width = width;
        this.height = height;
        var count = checked(width * height);
        vegetation = new float[count];
        rock = new float[count];
        sky = new float[count];
        weights = new float[count];
    }

    public void Add(SemanticMap tile, int left, int top)
    {
        var outside = left < 0 || top < 0 || left + tile.Width > width || top + tile.Height > height;
        if (outside)
        {
            throw new ArgumentOutOfRangeException(nameof(left), "The tile must lie inside the map.");
        }

        for (var y = 0; y < tile.Height; y++)
        {
            var rowWeight = EdgeWeight(y, tile.Height, top == 0, top + tile.Height == height);
            for (var x = 0; x < tile.Width; x++)
            {
                var columnWeight = EdgeWeight(x, tile.Width, left == 0, left + tile.Width == width);
                var weight = rowWeight * columnWeight;
                var source = y * tile.Width + x;
                var destination = (top + y) * width + left + x;
                vegetation[destination] += weight * tile.Vegetation[source] / 255f;
                rock[destination] += weight * tile.Rock[source] / 255f;
                sky[destination] += weight * tile.Sky[source] / 255f;
                weights[destination] += weight;
            }
        }
    }

    /// <summary>Returns the blended probabilities. Every cell must be covered by at least one tile.</summary>
    public SemanticProbabilityPlanes Build()
    {
        var count = weights.Length;
        var result = new SemanticProbabilityPlanes(width, height);
        for (var index = 0; index < count; index++)
        {
            var weight = weights[index];
            if (weight <= 0)
            {
                throw new InvalidOperationException("Semantic tiles did not cover the whole photograph.");
            }

            result.Vegetation[index] = vegetation[index] / weight;
            result.Rock[index] = rock[index] / weight;
            result.Sky[index] = sky[index] / weight;
        }

        return result;
    }

    /// <summary>Blend only the outer feather of refined areas into the original whole-photo prediction.</summary>
    public void ApplyRefinements(SemanticProbabilityPlanes coarse)
    {
        for (var index = 0; index < weights.Length; index++)
        {
            var weight = weights[index];
            if (weight <= 0)
            {
                continue;
            }

            var retain = Math.Max(0, 1 - weight);
            var scale = 1 / Math.Max(1, weight);
            var contextRock = coarse.Rock[index];
            coarse.Sky[index] = sky[index] * scale + retain * coarse.Sky[index];
            coarse.Vegetation[index] = vegetation[index] * scale + retain * coarse.Vegetation[index];
            var available = Math.Max(0, 1 - coarse.Sky[index] - coarse.Vegetation[index]);
            var blended = rock[index] * scale + retain * contextRock;
            coarse.Rock[index] = Math.Min(available, Math.Max(contextRock, blended));
        }
    }

    private float EdgeWeight(int position, int length, bool startsAtImageEdge, bool endsAtImageEdge)
    {
        var fromStart = startsAtImageEdge ? FeatherCells : position + 1;
        var fromEnd = endsAtImageEdge ? FeatherCells : length - position;
        return Math.Min(FeatherCells, Math.Min(fromStart, fromEnd)) / (float)FeatherCells;
    }
}
