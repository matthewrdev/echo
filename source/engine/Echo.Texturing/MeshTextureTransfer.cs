using Echo.Meshing;
using Echo.Models;
using Echo.Texturing.Charts;
using Echo.Texturing.Layout;
using SkiaSharp;

namespace Echo.Texturing;

public sealed class MeshTextureTransfer : IMeshTextureTransfer
{
    private readonly ITexturePatchBuilder charts;
    private readonly ITexturePatchPacker packer;
    private readonly IMeshRaycasterFactory surfaces;

    public MeshTextureTransfer(ITexturePatchBuilder charts, ITexturePatchPacker packer, IMeshRaycasterFactory surfaces)
    {
        this.charts = charts;
        this.packer = packer;
        this.surfaces = surfaces;
    }

    public TransferredMesh Bake(Surface source, IList<double[]> sourceUvs, SKBitmap texture,
        Surface target, int size, int quality, CancellationToken cancellation)
    {
        if (size is < 16 or > 8192)
        {
            throw new EchoException("Rebaking requires a texture size between 16 and 8192 pixels.", 2);
        }

        var project = new ProjectData();
        project.Settings.TextureSize = size;
        project.Settings.ComputeBackend = ComputeBackend.Cpu;
        var patches = charts.Build(project, new ReconstructionScene(), target, cancellation,
            boundaryPolicy: TextureChartBoundaryPolicy.Geometry);
        var gutter = size >= 1024 ? 2 : 1;
        var scale = packer.Pack(patches, size, gutter, cancellation, backend: ComputeBackend.Cpu);
        var mesh = new Surface();
        var uvs = new List<double[]>();
        foreach (var patch in patches)
        {
            cancellation.ThrowIfCancellationRequested();
            var lookup = new Dictionary<int, int>();
            foreach (var vertex in patch.Coordinates.Keys)
            {
                lookup.Add(vertex, mesh.Vertices.Count);
                mesh.Vertices.Add(target.Vertices[patch.SourceVertex(vertex)]);
                var pixel = patch.Coordinate(vertex, patch.QuarterTurns);
                uvs.Add([(patch.AtlasBounds.Left + pixel.X * scale) / size, (patch.AtlasBounds.Top + pixel.Y * scale) / size]);
            }

            foreach (var triangle in patch.Triangles)
            {
                mesh.Faces.Add([lookup[triangle[0]], lookup[triangle[1]], lookup[triangle[2]]]);
            }
        }

        if (mesh.Faces.Count != target.Faces.Count || scale <= 0)
        {
            throw new EchoException("Could not allocate a complete UV atlas. Increase the texture size.", 2);
        }

        using var index = surfaces.Create(source, cancellation);
        var sampler = new SurfaceColourSampler(source, sourceUvs, texture, index);
        using var atlas = TransferRasterizer.Render(mesh, uvs, size, gutter, sampler, cancellation);
        using var jpeg = atlas.Encode(SKEncodedImageFormat.Jpeg, quality) ?? throw new EchoException("Atlas encoding failed.");
        return new TransferredMesh(mesh, uvs, jpeg.ToArray());
    }
}
