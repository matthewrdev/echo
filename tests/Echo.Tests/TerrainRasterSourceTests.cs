using System.Text.Json;
using Echo.Export;
using Echo.Models;
using Echo.Pipeline.Exporting;

namespace Echo.Tests;

public sealed class TerrainRasterSourceTests
{
    private readonly IMappingTools mapping;

    public TerrainRasterSourceTests(IMappingTools mapping)
    {
        this.mapping = mapping;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Online DEM fetching preserves numeric heights and georeferences the returned extent before cropping", VerifyDownload);
        tests.Run("Terrain bounds reject inverted, nonfinite and oversized regions", () =>
        {
            Check(new TerrainBounds(150, -34, 150.01, -33.99).IsValid, "Local bounds accepted");
            Check(!new TerrainBounds(1, 0, 0, 1).IsValid, "Inverted bounds rejected");
            Check(!new TerrainBounds(0, 0, 1, 1).IsValid, "Oversized bounds rejected");
            Check(!new TerrainBounds(double.NaN, 0, 0.01, 0.01).IsValid, "Nonfinite bounds rejected");
        });
    }

    private void VerifyDownload()
    {
        var folder = Directory.CreateTempSubdirectory("echo-terrain-source-");
        try
        {
            var raster = Path.Combine(folder.FullName, "fixture.tif");
            mapping.Run("gdal_create", "-of", "GTiff", "-outsize", "16", "16", "-ot", "Float32", "-burn", "123.5",
                "-a_srs", "EPSG:4326", "-a_ullr", "-0.003", "0.003", "0.003", "-0.003", raster);
            using var handler = new TestTerrainSourceHandler(File.ReadAllBytes(raster));
            using var http = new HttpClient(handler);
            var resolver = new TerrainRasterSourceResolver(http, mapping);
            var bounds = new TerrainBounds(-0.001, -0.001, 0.001, 0.001);
            var result = resolver.Resolve("https://terrain.test/dem/ImageServer", folder.FullName, bounds, true, 32,
                folder.FullName, CancellationToken.None);
            Check(handler.Requests.Count == 2, "Requests service export and raster once each");
            var query = Uri.UnescapeDataString(handler.Requests[0].Query);
            Check(query.Contains("pixelType=F32", StringComparison.Ordinal) && query.Contains("\"rasterFunction\":\"None\"", StringComparison.Ordinal),
                "Requests real elevation values rather than a rendered hillshade");
            using var info = JsonDocument.Parse(mapping.Run("gdalinfo", "-json", "-stats", result));
            var transform = info.RootElement.GetProperty("geoTransform");
            Check(Math.Abs(transform[0].GetDouble() + .001) < 1e-10 && Math.Abs(transform[3].GetDouble() - .001) < 1e-10,
                "Output is cropped to requested WGS84 bounds");
            Check(Math.Abs(info.RootElement.GetProperty("bands")[0].GetProperty("minimum").GetDouble() - 123.5) < .01,
                "Floating-point metres are preserved");
            Check(resolver.Resolve("fixture.tif", folder.FullName, null, true, 32, folder.FullName, CancellationToken.None) == raster,
                "Existing local manifest semantics are preserved");
            handler.Fail = true;
            try
            {
                resolver.Resolve("https://terrain.test/dem/ImageServer", folder.FullName, bounds, true, 32, folder.FullName, CancellationToken.None);
                throw new InvalidOperationException("Missing coverage must be reported");
            }
            catch (EchoException error)
            {
                Check(error.Message.Contains("No coverage", StringComparison.Ordinal), "Provider error is actionable");
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
