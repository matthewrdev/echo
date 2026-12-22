using Echo.Models;

namespace Echo.SceneSemantics;

public interface ISceneSegmentationSession : IDisposable
{
    SceneObjectMask SegmentObjects(string imagePath, CancellationToken cancellation);
    // Independent image calls may run concurrently; disposal follows their completion.
    SemanticMap Segment(string imagePath, string imageId, SemanticInferencePlan plan, CancellationToken cancellation,
        CameraPose? georeferencedPose = null);
}
