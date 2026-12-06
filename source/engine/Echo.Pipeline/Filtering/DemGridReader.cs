using System.Globalization;
using System.Runtime.InteropServices;
using Echo.Export;
using Echo.Geometry;
using Echo.Models;
using Echo.Pipeline.Exporting;

namespace Echo.Pipeline.Filtering;

public sealed class DemGridReader : IDemGridReader
{
    private readonly ITerrainRasterSourceResolver sources;
    private readonly IMappingTools tools;

    public DemGridReader(ITerrainRasterSourceResolver sources, IMappingTools tools)
    {
        this.sources = sources;
        this.tools = tools;
    }

    public DemElevationGrid Read(ProjectDemSource source, string root, TerrainBounds bounds, CancellationToken cancellation)
    {
        const int size = 512;
        var work = Path.Combine(Path.GetTempPath(), "echo-dem-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            // Let the resolver download online sources; local rasters are warped only once below.
            var remote = Uri.TryCreate(source.Source, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
            var input = sources.Resolve(source.Source, root, remote ? bounds : null, true, size, work, cancellation);
            var raster = Path.Combine(work, "visibility.tif");
            var raw = Path.Combine(work, "visibility.bin");
            tools.Run("gdalwarp", "-novshiftgrid", "-t_srs", "EPSG:4326", "-te", Number(bounds.West), Number(bounds.South),
                Number(bounds.East), Number(bounds.North), "-ts", "512", "512", "-r", "bilinear", "-ot", "Float32",
                "-dstnodata", "-999999", input, raster);
            cancellation.ThrowIfCancellationRequested();
            tools.Run("gdal_translate", "-q", "-of", "ENVI", "-b", "1", raster, raw);
            var header = File.ReadAllLines(Path.ChangeExtension(raw, ".hdr"));
            if (!BitConverter.IsLittleEndian || !header.Any(line => line.Trim() == "byte order = 0"))
            {
                throw new EchoException("DEM elevations must be little-endian Float32 values.", 2);
            }

            var bytes = File.ReadAllBytes(raw);
            if (bytes.Length != size * size * sizeof(float))
            {
                throw new EchoException("DEM raster dimensions do not match its elevation samples.", 2);
            }

            cancellation.ThrowIfCancellationRequested();
            return new DemElevationGrid(size, size, bounds.West, bounds.North,
                (bounds.East - bounds.West) / size, (bounds.North - bounds.South) / size,
                MemoryMarshal.Cast<byte, float>(bytes).ToArray());
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    private string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
