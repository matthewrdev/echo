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
        var protectCompletion = project.Settings.MeshCompleteSurface && project.Settings.MeshCloseInteriorHoles;
        if (!enabled && !protectCompletion)
        {
            return SurfaceVisibilityFilter.Filter(surface, project, scene, maps, cancellation, work, progress, compute, depthContext);
        }

        if (!(voxelSize > 0) || !double.IsFinite(voxelSize))
        {
            throw new ArgumentOutOfRangeException(nameof(voxelSize));
        }

        depthContext ??= new MeshDepthContext(project, scene, maps);
        using var visibility = enabled ? new SurfaceTriangleIndex(surface, cancellation, work) : null;
        var evidence = visibility == null ? null
            : new VegetationCompletionEvidence(depthContext.Views, depthContext.Photos, semantics, visibility, voxelSize * 8);
        var retained = 0;
        var preserved = 0;
        bool Retain(SurfaceTriangle triangle)
        {
            if (protectCompletion && !SurfaceVisibilityEvidence.ConfirmsOpening(triangle, depthContext.Views,
                project.Settings.CloudDepthTolerance, voxelSize))
            {
                preserved++;
                return true;
            }

            if (evidence == null || !evidence.Accepts(triangle))
            {
                return false;
            }

            retained++;
            return true;
        }

        // Canopy evidence can still retain vegetation above visible ground,
        // even after depth observations have confirmed an opening.
        var coherent = protectCompletion && project.Settings.MeshBoundaryTrim.UsesSubjectField()
            && project.Settings.ProcessingKind == ProcessingKind.Model;
        var result = SurfaceVisibilityFilter.Filter(surface, depthContext.Views, project.Settings.CloudDepthTolerance,
            cancellation, Retain, work, progress, compute, project.Settings.ComputeBackend, coherent ? .75 * voxelSize : 0);
        if (protectCompletion)
        {
            progress?.Invoke(new OperationProgress("Surface continuity",
                $"Preserved {preserved:N0} completed triangles without consistent views through the surface."));
        }

        if (enabled)
        {
            progress?.Invoke(new OperationProgress("Vegetation completion",
                $"Preserved {retained:N0} canopy triangles confirmed by photographs despite background depth."));
        }

        return result;
    }
}
