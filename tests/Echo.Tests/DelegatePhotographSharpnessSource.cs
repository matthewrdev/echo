using Echo.Imaging;
using Echo.Models;

namespace Echo.Tests;

internal sealed class DelegatePhotographSharpnessSource : IPhotographSharpnessSource
{
    private readonly Func<string, CancellationToken, PhotographSharpnessMap> read;

    public DelegatePhotographSharpnessSource(Func<string, CancellationToken, PhotographSharpnessMap> read)
    {
        this.read = read;
    }

    public PhotographSharpnessMap Measure(SkiaSharp.SKBitmap bitmap, CancellationToken cancellation) => throw new NotSupportedException();

    public PhotographSharpnessMap Read(string path, CancellationToken cancellation) => read(path, cancellation);
}
