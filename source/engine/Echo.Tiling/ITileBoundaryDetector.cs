using Echo.Models;

namespace Echo.Tiling;

public interface ITileBoundaryDetector
{
    void Mark(Surface surface, Span<bool> locked, ComputeBackend backend,
        CancellationToken cancellation, Action<OperationProgress>? progress);
}
