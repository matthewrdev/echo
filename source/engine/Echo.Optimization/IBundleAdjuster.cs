using Echo.Models;

namespace Echo.Optimization;

public interface IBundleAdjuster
{
    string SolverImplementation
    {
        get;
    }

    RadialLens RefineRadial(ProjectData project, ReconstructionScene scene, IReadOnlyList<ImagePair> pairs,
        CancellationToken cancellation, Action<OperationProgress>? progress = null, BundleTrackCache? cache = null);

    void Refine(ProjectData project,
        ReconstructionScene scene,
        IReadOnlyList<ImagePair> pairs,
        CancellationToken cancellation,
        Action<ReconstructionScene>? checkpoint = null,
        Action<OperationProgress>? progress = null,
        IReadOnlySet<string>? groundControlIds = null, Func<bool>? previewRequested = null, BundleTrackCache? cache = null);
}
