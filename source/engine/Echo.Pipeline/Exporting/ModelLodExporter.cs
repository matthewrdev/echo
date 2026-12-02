using Echo.Export;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Simplification;
using Echo.Tiling;

namespace Echo.Pipeline.Exporting;

public sealed class ModelLodExporter : IModelLodExporter
{
    private readonly IEdgeCollapse simplifier;
    private readonly IGlbWriter glb;
    private readonly IFileOperations files;

    public ModelLodExporter(IEdgeCollapse simplifier, IGlbWriter glb, IFileOperations files)
    {
        this.simplifier = simplifier;
        this.glb = glb;
        this.files = files;
    }

    public void Write(string directory, TexturedRunMesh source, IReadOnlyList<int> triangleBudgets,
        bool validate, CancellationToken cancellation)
    {
        ModelLodBudgets.Validate(triangleBudgets);
        var surface = source.Surface;
        if (surface.Faces.Count == 0 || source.Uvs.Count != surface.Vertices.Count)
        {
            throw new EchoException("Model LOD outputs require a saved textured mesh with UVs.", 2);
        }

        var outputs = new ModelLodOutput[triangleBudgets.Count];
        IList<double[]> uvs = source.Uvs;
        for (var level = triangleBudgets.Count - 1; level >= 0; level--)
        {
            cancellation.ThrowIfCancellationRequested();
            var budget = triangleBudgets[level];
            if (surface.Faces.Count > budget)
            {
                var reducedUvs = new List<double[]>();
                surface = simplifier.ReduceTextured(surface, budget, uvs,
                    TileGeometry.BoundaryVertices(surface, cancellation), reducedUvs, cancellation);
                uvs = reducedUvs;
            }

            var uri = FormattableString.Invariant($"lod-{level}.glb");
            var path = Path.Combine(directory, uri);
            using (var atlas = File.OpenRead(source.Atlas))
            {
                glb.Write(path, surface, uvs, atlas);
            }

            if (validate)
            {
                glb.Inspect(path);
            }

            outputs[level] = new ModelLodOutput(level, budget, surface.Faces.Count, uri, new FileInfo(path).Length);
        }

        files.AtomicJson(Path.Combine(directory, "model-lods.json"), new
        {
            version = 1,
            levels = outputs,
            note = "Triangle budgets are targets. Preserving UV seams and mesh boundaries can prevent reaching a target."
        });
    }

}
