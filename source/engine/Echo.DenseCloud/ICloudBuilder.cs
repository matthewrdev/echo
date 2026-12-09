using Echo.Models;
using Echo.Projects;
using Echo.Storage.Artifacts;
using Echo.Storage;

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
    DenseCloudReport Report(DenseCloudData cloud);
    void Write(string path, DenseCloudData cloud);
    DenseCloudData Read(string path, DenseCloudReport report, BulkDataSession? session = null);

    /// <summary>Reads the saved cloud in blocks without holding every sample in memory.</summary>
    void Stream(string path, DenseCloudReport report, Action<DenseSample[], int> block, CancellationToken cancellation);
}
