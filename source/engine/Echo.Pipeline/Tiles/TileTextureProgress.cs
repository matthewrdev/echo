using Echo.Models;
using Echo.Pipeline.Texture;
using Echo.Tiling;

namespace Echo.Pipeline.Tiles;

internal sealed class TileTextureProgress
{
    private readonly Action<OperationProgress> report;
    private readonly Settings settings;
    private readonly int total;
    private readonly string[] stages = ["Shared exposure", "Texture tiles", "Save hierarchy"];
    private readonly object gate = new();
    private int completed;

    public TileTextureProgress(TileNode root, Settings settings, Action<OperationProgress> report)
    {
        this.settings = settings;
        this.report = report;
        total = Count(root);
    }

    public void Shared(OperationProgress update)
    {
        report(update with
        {
            Message = $"Preparing shared exposure for {total:N0} tiles. {update.Message}",
            StageSteps = stages,
            StageStepIndex = 0
        });
    }

    public TextureProgress Begin(TileNode tile, int level)
    {
        var description = $"Level {level} · {tile.Id}";
        var result = new TextureProgress(settings, update => report(update with
        {
            Message = $"{description} · {Volatile.Read(ref completed):N0} of {total:N0} saved. {update.Operation}: {update.Message}",
            Steps = update.StageSteps,
            StepIndex = update.StageStepIndex,
            StageSteps = stages,
            StageStepIndex = 1
        }), tiled: true);
        result.Report(new OperationProgress("Load inputs", $"Loading {tile.Triangles:N0} triangles and checking saved texture work…"));
        return result;
    }

    public void Saved()
    {
        lock (gate)
        {
            completed++;
            report(new OperationProgress("Saved textured tile", $"{completed:N0} of {total:N0} textured tiles saved and reusable on resume.",
                completed, total, "tiles")
            {
                StageSteps = stages,
                StageStepIndex = 1,
                Steps = []
            });
        }
    }

    public void SaveHierarchy()
    {
        report(new OperationProgress("Save hierarchy", $"All {total:N0} tiles saved. Writing the LOD hierarchy…")
        {
            StageSteps = stages,
            StageStepIndex = 2,
            Steps = []
        });
    }

    private int Count(TileNode tile)
    {
        var count = 1;
        foreach (var child in tile.Children)
        {
            count += Count(child);
        }

        return count;
    }
}
