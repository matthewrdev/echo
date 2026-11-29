using Echo.Projects;
using Echo.Storage.Artifacts;

namespace Echo.Pipeline.Tiles;

public interface ITilePackageWriter
{
    void Write(IProjectStore store, string texturePath, string directory, BulkDataSession session,
        bool validate, CancellationToken cancellation);
}
