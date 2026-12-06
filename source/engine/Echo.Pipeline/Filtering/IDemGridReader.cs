using Echo.Geometry;
using Echo.Models;
using Echo.Pipeline.Exporting;

namespace Echo.Pipeline.Filtering;

public interface IDemGridReader
{
    DemElevationGrid Read(ProjectDemSource source, string root, TerrainBounds bounds, CancellationToken cancellation);
}
