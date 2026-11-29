namespace Echo.Pipeline.Exporting;

public interface ITerrainRasterSourceResolver
{
    string Resolve(string source, string root, TerrainBounds? bounds, bool elevation, int size, string work, CancellationToken cancellation);
}
