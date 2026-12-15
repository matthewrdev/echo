using Echo.Models;
using SkiaSharp;

namespace Echo.Imaging;

public interface IPhotographSharpnessSource
{
    PhotographSharpnessMap Measure(SKBitmap bitmap, CancellationToken cancellation);
    PhotographSharpnessMap Read(string path, CancellationToken cancellation);
}
