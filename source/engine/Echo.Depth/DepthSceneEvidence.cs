using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Depth;

// Immutable for one depth stage. Keep reliable observations in original order
// so projection, median selection and equal-distance tie breaking stay unchanged.
public sealed class DepthSceneEvidence
{
    private readonly Dictionary<string, int> cameraIds;
    private readonly IList<DepthScenePoint> points;

    public DepthSceneEvidence(ReconstructionScene scene, CancellationToken cancellation, WorkBuffers? work = null)
    {
        cancellation.ThrowIfCancellationRequested();
        var cameras = scene.Cameras.ToDictionary(camera => camera.ImageId, StringComparer.Ordinal);
        cameraIds = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var camera in scene.Cameras)
        {
            cameraIds.Add(camera.ImageId, cameraIds.Count);
        }

        points = work?.List(new DepthScenePointCodec()) ?? new List<DepthScenePoint>(scene.Points.Count);
        OriginalCount = scene.Points.Count;
        foreach (var point in scene.Points)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!double.IsFinite(point.Error) || point.Error > 4)
            {
                continue;
            }

            if (!DepthRangeEstimator.HasReliableTriangulation(point, cameras))
            {
                RejectedObservations++;
                continue;
            }

            points.Add(new DepthScenePoint(new V3(point.Position), cameraIds[point.ImageA], cameraIds[point.ImageB]));
        }
    }

    internal IEnumerable<DepthScenePoint> Points => points;
    internal int CameraId(string imageId) => cameraIds.GetValueOrDefault(imageId, -1);
    internal int OriginalCount
    {
        get;
    }
    internal int RejectedObservations
    {
        get;
    }
    public long StorageBytes => (long)OriginalCount * 32;
}
