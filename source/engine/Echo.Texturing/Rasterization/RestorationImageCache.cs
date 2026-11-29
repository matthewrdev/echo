using Echo.Projects;
using SkiaSharp;

namespace Echo.Texturing.Rasterization;

// Bounded working set; originals are only decoded, never modified on disk.
internal sealed class RestorationImageCache : IDisposable
{
    private readonly IProjectPaths store;
    private readonly int maximumDimension;
    private readonly Dictionary<string, SKBitmap> images = [];
    private readonly Queue<string> order = [];

    public RestorationImageCache(IProjectPaths store, int maximumDimension = 0)
    {
        this.store = store;
        this.maximumDimension = maximumDimension;
    }

    public SKBitmap Get(RestorationPhoto photo)
    {
        if (images.TryGetValue(photo.Photo.Id, out var existing))
        {
            return existing;
        }

        while (images.Count >= (maximumDimension > 0 ? 12 : 2))
        {
            var oldest = order.Dequeue();
            images[oldest].Dispose();
            images.Remove(oldest);
        }

        using var codec = SKCodec.Create(store.PathFor(photo.Photo.Source))
            ?? throw new Echo.Models.EchoException($"Cannot decode restoration photograph {photo.Photo.Name}.");
        var dimensions = maximumDimension > 0
            ? codec.GetScaledDimensions(Math.Min(1f, (float)maximumDimension / Math.Max(codec.Info.Width, codec.Info.Height)))
            : new SKSizeI(codec.Info.Width, codec.Info.Height);
        var bitmap = new SKBitmap(dimensions.Width, dimensions.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var result = codec.GetPixels(bitmap.Info, bitmap.GetPixels());
        if (result != SKCodecResult.Success)
        {
            bitmap.Dispose();
            throw new Echo.Models.EchoException($"Cannot read restoration photograph {photo.Photo.Name}: {result}.");
        }

        images.Add(photo.Photo.Id, bitmap);
        order.Enqueue(photo.Photo.Id);
        return bitmap;
    }

    public void Dispose()
    {
        foreach (var image in images.Values)
        {
            image.Dispose();
        }
    }
}
