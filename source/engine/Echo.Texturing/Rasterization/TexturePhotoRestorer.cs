using Echo.Geometry;
using Echo.Meshing;
using Echo.Models;
using Echo.Projects;
using SkiaSharp;

namespace Echo.Texturing.Rasterization;

public sealed class TexturePhotoRestorer : ITexturePhotoRestorer
{
    private readonly IMeshRaycasterFactory raycasters;
    private readonly ILensFlareEstimator flareEstimator;

    public TexturePhotoRestorer(IMeshRaycasterFactory raycasters, ILensFlareEstimator flareEstimator)
    {
        this.raycasters = raycasters;
        this.flareEstimator = flareEstimator;
    }

    public void Apply(IProjectPaths store, ProjectData project, ReconstructionScene scene, Surface mesh,
        TextureResult texture, Span<SKColor> pixels, CancellationToken cancellation, Action<OperationProgress>? progress)
    {
        var strokes = project.Settings.TextureRestoration?.Strokes ?? [];
        if (strokes.Count == 0 && !project.Settings.TextureCorrectLensFlare)
        {
            return;
        }

        project.Settings.TextureRestoration?.Validate();
        var photographs = project.Images.Where(photo => photo.Enabled && !photo.Discarded).ToDictionary(photo => photo.Id);
        var photos = scene.Cameras.Where(camera => photographs.ContainsKey(camera.ImageId))
            .ToDictionary(camera => camera.ImageId, camera => new RestorationPhoto(photographs[camera.ImageId], camera));
        foreach (var stroke in strokes)
        {
            if (!photos.ContainsKey(stroke.SourceImageId))
            {
                throw new EchoException($"Restoration photograph {stroke.SourceImageId} is missing, disabled, or has no aligned camera.", 2);
            }
        }

        progress?.Invoke(new OperationProgress("Photo restoration", "Preparing surface visibility checks…"));
        using var rays = raycasters.Create(mesh, cancellation);
        using var images = new RestorationImageCache(store);
        Dictionary<string, LensFlareField> flare = [];
        if (project.Settings.TextureCorrectLensFlare)
        {
            progress?.Invoke(new OperationProgress("Lens flare correction", "Comparing overlapping photographs for a consistent veiling wash…"));
            flare = flareEstimator.Estimate(store, mesh, photos, rays, cancellation)
                .Where(pair => pair.Value.HasCorrection).ToDictionary(pair => pair.Key, pair => pair.Value);
        }

        var pass = new TextureRestorationPass(mesh, texture, photos, rays, images, flare, cancellation);
        pass.CorrectFlare(pixels);
        for (var index = 0; index < strokes.Count; index++)
        {
            progress?.Invoke(new OperationProgress("Photo restoration", "Projecting restoration strokes…", index, strokes.Count, "strokes"));
            pass.Paint(strokes[index], pixels);
        }

        progress?.Invoke(new OperationProgress("Photo restoration",
            $"Restored {pass.RestoredTexels:N0} texel samples; corrected flare in {pass.FlareTexels:N0} texels. Original photographs are unchanged.",
            strokes.Count, strokes.Count, "strokes"));
    }
}
