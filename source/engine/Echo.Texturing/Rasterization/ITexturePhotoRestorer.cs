using Echo.Models;
using Echo.Projects;
using SkiaSharp;

namespace Echo.Texturing.Rasterization;

public interface ITexturePhotoRestorer
{
    void Apply(IProjectPaths store, ProjectData project, ReconstructionScene scene, Surface mesh,
        TextureResult texture, Span<SKColor> pixels, CancellationToken cancellation, Action<OperationProgress>? progress);
}
