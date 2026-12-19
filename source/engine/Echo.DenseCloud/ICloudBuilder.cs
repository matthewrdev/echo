using Echo.Models;
using Echo.Projects;

namespace Echo.DenseCloud;

public interface ICloudBuilder
{
    DenseCloudData Build(IProjectPaths store,
        ProjectData project,
        ReconstructionScene scene,
        IReadOnlyList<DepthMap> maps,
        CancellationToken cancellation,
        Action<DenseCloudProgress>? progress = null,
        Action<DenseCloudReport>? preview = null, IList<DenseSample>? samples = null, Func<bool>? previewRequested = null);
}
