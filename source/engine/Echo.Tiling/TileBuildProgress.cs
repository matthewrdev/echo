using Echo.Models;

namespace Echo.Tiling;

internal sealed class TileBuildProgress
{
    private readonly Action<OperationProgress>? publish;
    private readonly int total;
    private readonly Func<int>? completed;
    private int current;
    private TilePlan? tile;

    public TileBuildProgress(Action<OperationProgress>? publish, int total, int offset = 0, Func<int>? completed = null)
    {
        this.publish = publish;
        this.total = total;
        current = offset;
        this.completed = completed;
    }

    public void Begin(TilePlan tile)
    {
        this.tile = tile;
        current++;
        Report(new OperationProgress("Extract tile", $"Preparing {tile.Faces.Count:N0} triangles for a {tile.TriangleBudget:N0}-triangle budget."));
    }

    public void Report(OperationProgress update)
    {
        publish?.Invoke(update with
        {
            Operation = $"Tile {tile!.Id} · {update.Operation}",
            Message = completed == null
                ? $"LOD level {tile.Level}, tile {current:N0} of {total:N0} ({tile.Id}): {update.Message}"
                : $"LOD level {tile.Level}, tile {tile.Id}; {completed():N0} of {total:N0} tiles saved: {update.Message}"
        });
    }
}
