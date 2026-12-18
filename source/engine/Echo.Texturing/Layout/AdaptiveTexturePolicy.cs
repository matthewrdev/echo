using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Texturing.Layout;

public static class AdaptiveTexturePolicy
{
    public static bool Enabled(ProjectData project, WorkBuffers? work)
    {
        var settings = project.Settings;
        var automatic = settings.TexturePriority == null && !settings.OptimiseVegetation && !settings.TextureJointSolve;
        var standardCharts = settings.TextureChartAngle == 60 && settings.TextureChartFaces >= 512;
        var modelAtlas = settings.ProcessingKind == ProcessingKind.Model && settings.TextureSize >= 2048;
        var eligible = automatic && standardCharts && modelAtlas;
        if (!eligible)
        {
            return false;
        }

        // Decide from the stage plan before hashing the checkpoint. Transient
        // cache occupancy and worker scheduling must never change the layout.
        var available = work?.Resources?.Plan.WorkingBytes ?? long.MaxValue;
        return ScratchBytes(project, settings.FaceLimit) <= available;
    }

    internal static long ScratchBytes(ProjectData project, int faces)
    {
        // Geometry snapshot, diffusion buffers, geodesic queue and cut graphs,
        // plus a single downsampled depth image shared by all camera passes.
        var pixels = project.Images.Select(photo => ((photo.Width + 7L) / 8) * ((photo.Height + 7L) / 8))
            .DefaultIfEmpty().Max();
        return 640L * faces + sizeof(float) * pixels;
    }
}
