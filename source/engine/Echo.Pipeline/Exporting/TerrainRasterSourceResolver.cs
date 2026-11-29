using System.Globalization;
using System.Text.Json;
using Echo.Export;
using Echo.Models;

namespace Echo.Pipeline.Exporting;

public sealed class TerrainRasterSourceResolver : ITerrainRasterSourceResolver
{
    private readonly HttpClient http;
    private readonly IMappingTools tools;

    public TerrainRasterSourceResolver(HttpClient http, IMappingTools tools)
    {
        this.http = http;
        this.tools = tools;
    }

    public string Resolve(string source, string root, TerrainBounds? bounds, bool elevation, int size, string work, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (bounds != null && !bounds.IsValid)
        {
            throw new EchoException("Choose a local terrain extent under half a degree, away from the poles and date line.", 2);
        }

        var remote = Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
        var layer = elevation ? "dem-source" : "imagery-source";
        var input = remote
            ? Download(uri!, bounds ?? throw new EchoException("Online terrain sources require an extent.", 2), elevation, size, work, layer, cancellation)
            : Path.GetFullPath(source, root);
        if (bounds == null)
        {
            return input;
        }

        var cropped = Path.Combine(work, layer + "-cropped.tif");
        tools.Run("gdalwarp", "-novshiftgrid", "-t_srs", "EPSG:4326", "-te", Number(bounds.West), Number(bounds.South),
            Number(bounds.East), Number(bounds.North), "-ts", size.ToString(CultureInfo.InvariantCulture), size.ToString(CultureInfo.InvariantCulture),
            "-r", "bilinear", input, cropped);
        cancellation.ThrowIfCancellationRequested();
        return cropped;
    }

    private string Download(Uri service, TerrainBounds bounds, bool elevation, int size, string work, string layer, CancellationToken cancellation)
    {
        var imageService = service.AbsolutePath.TrimEnd('/').EndsWith("/ImageServer", StringComparison.OrdinalIgnoreCase);
        var mapService = service.AbsolutePath.TrimEnd('/').EndsWith("/MapServer", StringComparison.OrdinalIgnoreCase);
        if (!imageService && !mapService || elevation && !imageService)
        {
            throw new EchoException("Use an ArcGIS ImageServer for elevation, or an ImageServer/MapServer for imagery, or choose a local raster.", 2);
        }

        var operation = new UriBuilder(service) { Path = service.AbsolutePath.TrimEnd('/') + (imageService ? "/exportImage" : "/export") };
        var pixelSize = Math.Clamp(size, 64, 2048).ToString(CultureInfo.InvariantCulture);
        var query = $"f=json&bbox={Number(bounds.West)},{Number(bounds.South)},{Number(bounds.East)},{Number(bounds.North)}"
            + $"&bboxSR=4326&imageSR=4326&size={pixelSize},{pixelSize}&format={(elevation ? "tiff" : "png24")}";
        if (elevation)
        {
            query += "&pixelType=F32&noData=-999999&renderingRule=" + Uri.EscapeDataString("{\"rasterFunction\":\"None\"}");
        }

        operation.Query = string.IsNullOrEmpty(service.Query) ? query : service.Query.TrimStart('?') + "&" + query;
        using var response = http.GetAsync(operation.Uri, cancellation).GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
        using var content = response.Content.ReadAsStream(cancellation);
        using var document = JsonDocument.Parse(content);
        var value = document.RootElement;
        if (!value.TryGetProperty("href", out var href) || !value.TryGetProperty("extent", out var extent))
        {
            var message = value.TryGetProperty("error", out var error) && error.TryGetProperty("message", out var detail)
                ? detail.GetString() : "No raster was returned for this area.";
            throw new EchoException("Terrain source: " + message, 2);
        }

        var spatialReference = extent.GetProperty("spatialReference");
        if (!spatialReference.TryGetProperty("wkid", out var code) || code.GetInt32() != 4326)
        {
            throw new EchoException("Terrain source did not return the requested WGS84 extent.", 2);
        }

        var download = new Uri(service, href.GetString());
        if (download.Scheme is not ("http" or "https"))
        {
            throw new EchoException("Terrain source returned an unsupported download URL.", 2);
        }

        var raw = Path.Combine(work, layer + (elevation ? ".tif" : ".png"));
        using (var raster = http.GetAsync(download, HttpCompletionOption.ResponseHeadersRead, cancellation).GetAwaiter().GetResult())
        {
            raster.EnsureSuccessStatusCode();
            using var input = raster.Content.ReadAsStream(cancellation);
            using var output = File.Create(raw);
            input.CopyToAsync(output, cancellation).GetAwaiter().GetResult();
        }

        var registered = Path.Combine(work, layer + "-registered.tif");
        tools.Run("gdal_translate", "-of", "GTiff", "-a_srs", "EPSG:4326", "-a_ullr",
            Number(extent.GetProperty("xmin").GetDouble()), Number(extent.GetProperty("ymax").GetDouble()),
            Number(extent.GetProperty("xmax").GetDouble()), Number(extent.GetProperty("ymin").GetDouble()), raw, registered);
        return registered;
    }

    private string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
