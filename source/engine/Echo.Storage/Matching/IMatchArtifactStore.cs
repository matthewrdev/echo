using Echo.Storage.Artifacts;
using Echo.Models;

namespace Echo.Storage.Matching;

public interface IMatchArtifactStore
{
    MatchArtifactHeader Header(string path);
    ImagePair Read(string path);
    void WriteStaged(StagedArtifactFiles staged, ImagePair pair, CancellationToken cancellation);
    void Write(string path, ImagePair pair, CancellationToken cancellation = default);
}
