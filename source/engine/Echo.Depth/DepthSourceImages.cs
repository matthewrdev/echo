using System.Buffers;
using System.Runtime.ExceptionServices;
using Echo.Models;
using Echo.Imaging;
using Echo.Projects;
using SkiaSharp;

namespace Echo.Depth;

internal sealed class DepthSourceImages : IDisposable
{
    private readonly IRasterImageService images;
    private readonly IProjectPaths store;
    private readonly Lock gate = new();
    private readonly Dictionary<string, Lazy<SKBitmap>> sources = new(StringComparer.Ordinal);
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

    public GrayscaleImage[] ReadLevels(Photo reference, DepthNeighbour[] neighbours, int width, bool filter,
        int workers, CancellationToken cancellation)
    {
        // The level already holds all these images until the stereo workers
        // finish. Use the same worker allowance while preparing them.
        var levels = new GrayscaleImage[neighbours.Length + 1];
        if (workers <= 1)
        {
            for (var index = 0; index < levels.Length; index++)
            {
                Read(index);
            }
        }
        else
        {
            var options = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = workers };
            try
            {
                Parallel.For(0, levels.Length, options, Read);
            }
            catch (AggregateException error) when (error.InnerExceptions.Count == 1)
            {
                ExceptionDispatchInfo.Throw(error.InnerExceptions[0]);
            }
        }

        return levels;

        void Read(int index)
        {
            var photo = index == 0 ? reference : neighbours[index - 1].Photo;
            levels[index] = ReadLevel(photo, width, filter, cancellation);
        }
    }

    public GrayscaleImage ReadLevel(Photo photo, int width, bool filter = false, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var key = new DepthImageLevelKey(store.PathFor(photo.Source), width, filter);
        if (decodedImages != null)
        {
            var shared = decodedImages.Levels.Rent(key, () => PrepareLevel(ReadSource(photo), width, filter, cancellation));
            lock (gate)
            {
                sharedLevels.Add(key);
            }

            return shared;
        }

        var gray = PrepareLevel(ReadSource(photo), width, filter, cancellation);
        lock (gate)
        {
            levelBuffers.Add(gray.Pixels);
        }

        return gray;
    }

    private SKBitmap ReadSource(Photo photo)
    {
        // One lease per source across all pyramid levels, even for photos
        // sharing the same path. Never hold the gate while decoding or
        // waiting on another image job's shared cache entry.
        Lazy<SKBitmap> source;
        lock (gate)
        {
            if (!sources.TryGetValue(photo.Source, out source!))
            {
                source = new Lazy<SKBitmap>(() =>
                {
                    var path = store.PathFor(photo.Source);
                    return decodedImages?.Rent(path, () => images.Decode(path)) ?? images.Decode(path);
                });
                sources.Add(photo.Source, source);
            }
        }

        return source.Value;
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
        foreach (var entry in sources)
        {
            var source = entry.Value;
            if (!source.IsValueCreated)
            {
                continue;
            }

            if (decodedImages == null)
            {
                source.Value.Dispose();
            }
            else
            {
                decodedImages.Return(store.PathFor(entry.Key));
            }
        }

        sources.Clear();
    }
}
