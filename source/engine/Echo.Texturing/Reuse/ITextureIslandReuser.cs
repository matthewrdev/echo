using Echo.Models;
using Echo.Texturing.Layout;
using SkiaSharp;

namespace Echo.Texturing.Reuse;

public interface ITextureIslandReuser
{
    bool Apply(Settings settings, TextureLayout layout, TextureResult texture, SKBitmap atlas,
        CancellationToken cancellation, Action<string>? progress = null);
}
