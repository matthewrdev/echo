using Echo.Compute;
using Echo.Meshing.Geometry;
using Echo.Meshing.Repair;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Meshing.Visibility;

public static class SurfaceVegetationVisibilityFilter
{
    public static Surface Filter(Surface surface, ProjectData project, ReconstructionScene scene,
        IReadOnlyList<DepthMap> maps, IReadOnlyDictionary<string, SemanticMap> semantics, double voxelSize,
        CancellationToken cancellation, WorkBuffers? work = null, Action<OperationProgress>? progress = null,
        IComputeService? compute = null, MeshDepthContext? depthContext = null)
    {
        var enabled = project.Settings.MeshCompleteSurface && project.Settings.OptimiseVegetation && semantics.Count >= 2;
        if (!enabled)
        {
            return SurfaceVisibilityFilter.Filter(surface, project, scene, maps, cancellation, work, progress, compute, depthContext);
        }

        if (!(voxelSize > 0) || !double.IsFinite(voxelSize))
        {
            throw new ArgumentOutOfRangeException(nameof(voxelSize));
        }

        depthContext ??= new MeshDepthContext(project, scene, maps);
        using var visibility = new SurfaceTriangleIndex(surface, cancellation, work);
        var evidence = new VegetationCompletionEvidence(depthContext.Views, depthContext.Photos, semantics, visibility, voxelSize * 8);
        var retained = 0;
        bool Retain(SurfaceTriangle triangle)
        {
            if (!evidence.Accepts(triangle))
            {
                return false;
            }

            retained++;
            return true;
        }

        // Ground seen through leaves is not proof that a photographed canopy is
        // empty. Only completed vegetation receives this exception; rock retains
        // the ordinary depth test, and unobserved back shells remain unsupported.
        var result = SurfaceVisibilityFilter.Filter(surface, depthContext.Views, project.Settings.CloudDepthTolerance,
            cancellation, Retain, work, progress, compute, project.Settings.ComputeBackend);
        progress?.Invoke(new OperationProgress("Vegetation completion",
            $"Preserved {retained:N0} canopy triangles confirmed by photographs despite background depth."));
        return result;
    }
}
