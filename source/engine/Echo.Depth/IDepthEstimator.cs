using Echo.Models;
using Echo.Projects;

namespace Echo.Depth;

public interface IDepthEstimator
{
    // Optional sky evidence only omits final-level work guaranteed to be removed.
    // The caller must still apply DepthSkyFilter to finish suppressing sky.
    DepthMap Estimate(IProjectPaths store,
        ProjectData project,
        ReconstructionScene scene,
        CameraPose camera,
        CancellationToken cancellation,
        int maxWorkers = 0,
        Action<string>? progress = null,
        Action<DepthLevelMetrics>? metrics = null,
        Action<ProcessingExecution>? execution = null,
        SubjectDistancePlan? subjectDistance = null,
        DepthDecodedImageCache? decodedImages = null,
        SemanticMap? skySemantics = null,
        DepthSceneEvidence? sceneEvidence = null,
        bool largeBatches = false);
}
