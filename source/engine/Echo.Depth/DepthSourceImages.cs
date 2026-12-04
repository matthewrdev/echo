using System.Buffers;
using Echo.Models;
using Echo.Imaging;
using Echo.Projects;
using SkiaSharp;

namespace Echo.Depth;

internal sealed class DepthSourceImages : IDisposable
{
    private readonly IRasterImageService images;
    private readonly IProjectPaths store;
    private readonly Dictionary<string, SKBitmap> sources = new(StringComparer.Ordinal);
    private readonly List<float[]> levelBuffers;
    private readonly DepthDecodedImageCache? decodedImages;
    private readonly List<DepthImageLevelKey> sharedLevels = [];

    public DepthSourceImages(IRasterImageService images, IProjectPaths store, int imageCount, DepthDecodedImageCache? decodedImages = null)
    {
        this.images = images;
        this.store = store;
        this.decodedImages = decodedImages;
        levelBuffers = new List<float[]>(imageCount);
    }

    public GrayscaleImage ReadLevel(Photo photo, int width, bool filter = false, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var key = new DepthImageLevelKey(store.PathFor(photo.Source), width, filter);
        if (decodedImages != null)
        {
            var shared = decodedImages.Levels.Rent(key, () => PrepareLevel(ReadSource(photo), width, filter, cancellation));
            sharedLevels.Add(key);
            return shared;
        }

        var gray = PrepareLevel(ReadSource(photo), width, filter, cancellation);
        levelBuffers.Add(gray.Pixels);
        return gray;
    }

    private SKBitmap ReadSource(Photo photo)
    {
        if (!sources.TryGetValue(photo.Source, out var source))
        {
            var path = store.PathFor(photo.Source);
            source = decodedImages?.Rent(path, () => images.Decode(path)) ?? images.Decode(path);
            sources.Add(photo.Source, source);
        }

        return source;
    }

    private GrayscaleImage PrepareLevel(SKBitmap source, int width, bool filter, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var size = images.ResizeDimensions(source.Width, source.Height, width);
        var pixels = ArrayPool<float>.Shared.Rent(checked(size.Width * size.Height));
        try
        {
            var gray = images.ResizeGray(source, width, pixels);
            if (filter)
            {
                // Fine stereo levels sample patches every two pixels. Four passes
                // give an effective sigma of 1.4, matching that wider footprint
                // without changing the validated single-pass filter arithmetic.
                var passes = gray.Width >= 1280 ? 4 : 1;
                for (var pass = 0; pass < passes; pass++)
                {
                    StereoImageFilter.Apply(pixels.AsSpan(0, gray.Width * gray.Height), gray.Width, gray.Height, cancellation);
                }
            }

            return gray;
        }
        catch
        {
            ArrayPool<float>.Shared.Return(pixels);
            throw;
        }
    }

    public void ReleaseLevel()
    {
        foreach (var buffer in levelBuffers)
        {
            ArrayPool<float>.Shared.Return(buffer);
        }

        levelBuffers.Clear();
        foreach (var key in sharedLevels)
        {
            decodedImages!.Levels.Return(key);
        }

        sharedLevels.Clear();
    }

    public void Dispose()
    {
        ReleaseLevel();
        foreach (var source in sources)
        {
            if (decodedImages == null)
            {
                source.Value.Dispose();
            }
            else
            {
                decodedImages.Return(store.PathFor(source.Key));
            }
        }

        sources.Clear();
    }
}
