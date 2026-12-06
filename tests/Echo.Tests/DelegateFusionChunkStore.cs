using Echo.Fusion;
using Echo.Models;

namespace Echo.Tests;

internal sealed class DelegateFusionChunkStore : IFusionChunkStore
{
    private readonly Func<long, int, Func<IList<VolumeSample>>, IEnumerable<VolumeSample>> readOrBuild;

    public DelegateFusionChunkStore(Func<long, int, Func<IList<VolumeSample>>, IEnumerable<VolumeSample>> readOrBuild)
    {
        this.readOrBuild = readOrBuild;
    }

    public bool SupportsConcurrentWrites => true;

    public IEnumerable<VolumeSample> ReadOrBuild(long first, int count, Func<IList<VolumeSample>> build)
        => readOrBuild(first, count, build);
}
