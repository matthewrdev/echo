using Echo.Models;
using Echo.Texturing.Charts;

namespace Echo.Tests;

internal sealed class FixedTextureChartWorkerPlanner : ITextureChartWorkerPlanner
{
    private readonly int workers;

    public FixedTextureChartWorkerPlanner(int workers)
    {
        this.workers = workers;
    }

    public int Count(Settings settings, int regions) => Math.Max(1, Math.Min(workers, regions));
}
