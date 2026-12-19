using Echo.Models;

namespace Echo.Cli.Commands.Processing;

internal static class VegetationMaskSuggestions
{
    public static IReadOnlyList<ExclusionRegion> Boxes(CloudSemanticGrid grid)
    {
        if (!double.IsFinite(grid.CellSize) || grid.CellSize <= 0)
        {
            throw new InvalidDataException("Invalid cloud semantic grid spacing.");
        }

        // Match the Mac crop editor. Every occupied cell in a four-cell-wide block must agree.
        const long lowBits = (3L << 42) | (3L << 21) | 3;
        var support = new Dictionary<long, int>();
        for (var index = 0; index < grid.Keys.Length; index++)
        {
            var key = grid.Keys[index] & ~lowBits;
            var count = support.GetValueOrDefault(key);
            if (count < 0)
            {
                continue;
            }

            var observed = grid.Counts[index] >= 4 && grid.MultipleViews[index];
            var vegetation = grid.Vegetation[index] >= 0.6 && grid.Rock[index] <= 0.25;
            support[key] = observed && vegetation ? count + 1 : -1;
        }

        return support.Where(item => item.Value >= 4)
            .OrderByDescending(item => item.Value).ThenBy(item => item.Key).Take(16)
            .Select(item => Box(item.Key, grid.CellSize)).ToList();
    }

    private static ExclusionRegion Box(long key, double size)
    {
        double Centre(int shift) => (((key >> shift) & 0x1FFFFF) - 0x100000 + 2) * size;
        var box = new ExclusionRegion
        {
            Mode = CropRegionMode.Exclude,
            CentreX = Centre(42),
            CentreY = Centre(21),
            CentreZ = Centre(0),
            Width = size * 4,
            Height = size * 4,
            Depth = size * 4
        };
        box.Validate();
        return box;
    }
}
