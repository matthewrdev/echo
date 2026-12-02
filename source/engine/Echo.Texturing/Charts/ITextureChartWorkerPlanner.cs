using Echo.Models;

namespace Echo.Texturing.Charts;

public interface ITextureChartWorkerPlanner
{
    int Count(Settings settings, int regions);
}
