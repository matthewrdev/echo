using SkiaSharp;

namespace Echo.Texturing;

public sealed class TexturePhotographLease : IDisposable
{
    private Action? release;

    internal TexturePhotographLease(SKBitmap bitmap, Action release)
    {
        Bitmap = bitmap;
        this.release = release;
    }

    public SKBitmap Bitmap
    {
        get;
    }

    public void Dispose() => Interlocked.Exchange(ref release, null)?.Invoke();
}
