using Echo.Models;

namespace Echo.Reconstruction;

public interface IVisualReconstructor
{
    ReconstructionScene? TryExtend(ProjectData project, List<ImagePair> pairs, ReconstructionScene scene,
        CancellationToken cancellation, Action<OperationProgress>? progress = null);

    ReconstructionScene? TryAlignVerified(ProjectData project, List<ImagePair> pairs,
        CancellationToken cancellation, Action<ReconstructionScene>? checkpoint = null, Action<OperationProgress>? progress = null, Func<bool>? previewRequested = null);
}
