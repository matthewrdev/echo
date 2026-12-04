using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Meshing.Visibility;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Meshing.Repair;

public static class SurfaceVegetationHoleRepair
{
    public static SurfaceHoleRepairResult Fill(Surface surface, IReadOnlyList<bool> vegetationVertices,
        ProjectData project, ReconstructionScene scene, IReadOnlyList<DepthMap> maps,
        IReadOnlyDictionary<string, SemanticMap> semantics, double voxelSize, CancellationToken cancellation,
        WorkBuffers? work = null, Action<OperationProgress>? progress = null, MeshDepthContext? depthContext = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (vegetationVertices.Count != surface.Vertices.Count)
        {
            throw new ArgumentException("Vegetation labels must match the surface vertices.", nameof(vegetationVertices));
        }

        if (!(voxelSize > 0) || !double.IsFinite(voxelSize))
        {
            throw new ArgumentOutOfRangeException(nameof(voxelSize));
        }

        var enabled = project.Settings.MeshCompleteSurface && project.Settings.OptimiseVegetation && semantics.Count >= 2;
        if (!enabled)
        {
            return new SurfaceHoleRepairResult(0, 0);
        }

        depthContext ??= new MeshDepthContext(project, scene, maps);
        using var visibility = new SurfaceTriangleIndex(surface, cancellation, work);
        var evidence = new VegetationCompletionEvidence(depthContext.Views, depthContext.Photos, semantics, visibility, voxelSize * 8);
        var boundaryEvidence = new Dictionary<int, bool>();
        bool Confirmed(int vertex)
        {
            if (vegetationVertices[vertex])
            {
                return true;
            }

            if (!boundaryEvidence.TryGetValue(vertex, out var confirmed))
            {
                confirmed = evidence.Supported(new V3(surface.Vertices[vertex]));
                boundaryEvidence.Add(vertex, confirmed);
            }

            return confirmed;
        }

        var before = surface.Faces.Count;
        var repaired = SurfaceHoleRepair.Fill(surface, voxelSize, cancellation,
            acceptsTriangle: evidence.Accepts, work: work, progress: progress, allowCurvedInference: true,
            acceptsBoundary: boundary => boundary.All(Confirmed), allowIrregularInference: true);
        if (surface.SourceImages.Count == before)
        {
            for (var index = before; index < surface.Faces.Count; index++)
            {
                surface.SourceImages.Add(string.Empty);
            }
        }

        return new SurfaceHoleRepairResult(repaired, surface.Faces.Count - before);
    }
}
