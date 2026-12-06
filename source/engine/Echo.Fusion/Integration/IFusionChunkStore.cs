using Echo.Models;

namespace Echo.Fusion;

public interface IFusionChunkStore
{
    bool SupportsConcurrentWrites => false;

    IEnumerable<VolumeSample> ReadOrBuild(long first, int count, Func<IList<VolumeSample>> build);
}
