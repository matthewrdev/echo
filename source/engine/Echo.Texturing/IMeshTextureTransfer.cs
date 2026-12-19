using Echo.Models;
using SkiaSharp;

namespace Echo.Texturing;

public interface IMeshTextureTransfer
{
    TransferredMesh Bake(Surface source, IList<double[]> sourceUvs, SKBitmap texture,
        Surface target, int size, int quality, CancellationToken cancellation);
}
