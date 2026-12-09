using Echo.Models;

namespace Echo.Pipeline.Semantics;

public interface ICloudSemanticGridStore
{
    void Write(string path, CloudSemanticGrid grid, CancellationToken cancellation);
    CloudSemanticGrid Read(string path, CancellationToken cancellation);
}
