using Echo.Tiling;
using Echo.Models;
using Echo.Projects;
using Echo.Storage.Artifacts;
using Echo.Texturing;

namespace Echo.Pipeline.Exporting;

public interface ITileExporter
{
    void Write(IProjectStore store, RunData run, string directory, TexturedRunMesh textured,
        TextureResult texture, BulkDataSession session, int depth, string? detailTile, int leafTextureSize, CancellationToken cancellation,
        bool compressOverview = true);
}
