using Echo.Models;

namespace Echo.Texturing.Charts;

public interface ITextureChartWorkerPlanner
{
    bool UsesReservations => false;
    int Count(Settings settings, int regions);
    Echo.Resources.ResourceLease? Reserve(Settings settings, int workers, CancellationToken cancellation) => null;
}
