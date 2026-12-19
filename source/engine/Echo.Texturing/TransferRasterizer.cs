using Echo.Geometry;
using Echo.Models;
using SkiaSharp;

namespace Echo.Texturing;

internal static class TransferRasterizer
{
    public static SKBitmap Render(Surface mesh, IList<double[]> uvs, int size, int gutter,
        SurfaceColourSampler sampler, CancellationToken cancellation)
    {
        var owners = new int[size * size];
        var distances = new float[owners.Length];
        Array.Fill(distances, float.PositiveInfinity);
        for (var i = 0; i < mesh.Faces.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = mesh.Faces[i];
            var triangle = new AtlasTriangle(uvs[face[0]], uvs[face[1]], uvs[face[2]], size);
            triangle.Claim(i + 1, size, gutter, owners, distances);
        }

        var pixels = new SKColor[owners.Length];
        var options = new ParallelOptions { CancellationToken = cancellation };
        Parallel.For(0, size, options, y =>
        {
            for (var x = 0; x < size; x++)
            {
                var offset = y * size + x;
                if (owners[offset] == 0)
                {
                    pixels[offset] = SKColors.Black;
                    continue;
                }

                var face = mesh.Faces[owners[offset] - 1];
                var triangle = new AtlasTriangle(uvs[face[0]], uvs[face[1]], uvs[face[2]], size);
                var weights = triangle.Weights(x + .5, y + .5);
                var a = new V3(mesh.Vertices[face[0]]);
                var b = new V3(mesh.Vertices[face[1]]);
                var c = new V3(mesh.Vertices[face[2]]);
                var normal = (b - a).Cross(c - a).Unit;
                var radius = Math.Max((b - a).Length, Math.Max((c - a).Length, (c - b).Length));
                pixels[offset] = sampler.Sample(a * weights.X + b * weights.Y + c * weights.Z, normal, radius);
            }
        });

        return new SKBitmap(size, size) { Pixels = pixels };
    }
}
