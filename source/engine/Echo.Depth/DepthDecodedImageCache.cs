using System.Buffers;
using Echo.Imaging;
using SkiaSharp;

namespace Echo.Depth;

public sealed class DepthDecodedImageCache : IDisposable
{
    private readonly DepthCache<string, SKBitmap> bitmaps;
    private readonly Action<string, SKBitmap>? onDecoded;

    public DepthDecodedImageCache(long idleBudget, Action<string, SKBitmap>? onDecoded = null)
    {
        this.onDecoded = onDecoded;
        var budget = Math.Max(0, idleBudget);
        bitmaps = new DepthCache<string, SKBitmap>(budget / 2,
            bitmap => (long)bitmap.RowBytes * bitmap.Height, bitmap => bitmap.Dispose());
        Levels = new DepthCache<DepthImageLevelKey, GrayscaleImage>(budget - budget / 2,
            image => (long)image.Pixels.Length * sizeof(float), image => ArrayPool<float>.Shared.Return(image.Pixels));
    }

    internal DepthCache<DepthImageLevelKey, GrayscaleImage> Levels
    {
        get;
    }

    internal SKBitmap Rent(string path, Func<SKBitmap> decode)
    {
        return bitmaps.Rent(path, onDecoded == null ? decode : () => Decode(path, decode));
    }

    private SKBitmap Decode(string path, Func<SKBitmap> decode)
    {
        // Lazy materialisation happens outside the cache lock and owns the bitmap
        // until the callback finishes. A failed callback must release native pixels.
        var bitmap = decode();
        try
        {
            onDecoded?.Invoke(path, bitmap);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    internal void Return(string path) => bitmaps.Return(path);

    public void Dispose()
    {
        Levels.Dispose();
        bitmaps.Dispose();
    }
}
