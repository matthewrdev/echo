namespace Echo.Texturing.Rasterization;

// A conservative image heuristic, not semantic sky segmentation. Only smooth,
// sky-coloured regions connected to the top border can move texture samples.
internal sealed class TextureSkyGuard
{
    // Negative cells can still be reached by the bounded edge extension.
    // Only unreached, semantically confirmed sky is excluded from the bake.
    internal const int Rejected = -2;

    private readonly int width;
    private readonly int cellSize;
    private readonly int[] nearest;

    internal TextureSkyGuard(int width, int cellSize, int[] nearest)
    {
        this.width = width;
        this.cellSize = cellSize;
        this.nearest = nearest;
    }

    public bool TryAdjust(ref double x, ref double y)
    {
        var column = Math.Clamp((int)(x / cellSize), 0, width - 1);
        var row = Math.Clamp((int)(y / cellSize), 0, nearest.Length / width - 1);
        var index = row * width + column;
        var safe = nearest[index];
        if (safe < 0 || safe == index)
        {
            return safe != Rejected;
        }

        x = (safe % width + .5) * cellSize;
        y = (safe / width + .5) * cellSize;
        return true;
    }
}
