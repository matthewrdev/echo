using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Tiling;

public interface ITileBuilder
{
    TileNode Build(Surface source, IReadOnlyList<int> levelBudgets, Action<string, Surface> save,
        CancellationToken cancellation, WorkBuffers? work = null, Action<OperationProgress>? progress = null,
        ITileBuildCheckpoint? checkpoint = null, TileBuildOptions? options = null);
}
