using Echo.Models;

namespace Echo.Tiling;

public interface ITileBuildCheckpoint
{
    TileGeometrySummary Build(string id, int triangleBudget,
        Func<Action<Surface>, TileGeometrySummary> generate);
}
