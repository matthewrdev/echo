using Echo.Projects;
using Echo.Storage.Artifacts;

namespace Echo.Pipeline.Tiles;

public interface ITilePackageWriter
{
    void WriteOpenSceneGraph(IProjectStore store, string texturePath, string directory, BulkDataSession session,
        CancellationToken cancellation);

    void Write(IProjectStore store, string texturePath, string directory, BulkDataSession session,
        bool validate, CancellationToken cancellation);
}
