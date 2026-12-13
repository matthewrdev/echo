using Echo.Export;
using Echo.Projects;

namespace Echo.Pipeline.Exporting;

public interface IRunExchangeService
{
    RunExchangeResult ExportTiles(IProjectStore store, string runId, string destination, int depth, string? detailTile, int leafTextureSize,
        CancellationToken cancellation);

    RunExchangeResult ExportModelLods(IProjectStore store, string runId, string destination, IReadOnlyList<int> triangleBudgets,
        CancellationToken cancellation);
    RunExchangeResult ExportSceneGraph(IProjectStore store, string runId, string destination, CancellationToken cancellation);
    RunExchangeResult ExportMesh(IProjectStore store, string runId, string destination, MeshExportFormat format, double? sizeMillimetres = null, bool includeMetadata = false);
    RunExchangeResult ExportImages(IProjectStore store, string runId, string destination);
    RunExchangeResult ExportPointCloud(IProjectStore store, string runId, string destination, PointCloudExportFormat format, string? crs = null);
}
