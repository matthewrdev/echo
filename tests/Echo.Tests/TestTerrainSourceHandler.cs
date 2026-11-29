using System.Net;

namespace Echo.Tests;

public sealed class TestTerrainSourceHandler : HttpMessageHandler
{
    private readonly byte[] raster;

    public TestTerrainSourceHandler(byte[] raster)
    {
        this.raster = raster;
    }

    public List<Uri> Requests { get; } = [];
    public bool Fail
    {
        get; set;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add(request.RequestUri!);
        HttpContent content = request.RequestUri!.AbsolutePath.EndsWith("/raster.tif", StringComparison.Ordinal)
            ? new ByteArrayContent(raster)
            : new StringContent(Fail
                ? """{"error":{"message":"No coverage for this area"}}"""
                : """{"href":"https://terrain.test/raster.tif","extent":{"xmin":-0.003,"ymin":-0.003,"xmax":0.003,"ymax":0.003,"spatialReference":{"wkid":4326}}}""");
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    }
}
