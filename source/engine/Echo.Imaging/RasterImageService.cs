using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Text;
using Echo.Models;
using Echo.Infrastructure;
using SkiaSharp;

namespace Echo.Imaging;

public sealed class RasterImageService : IRasterImageService
{
    private readonly IAtomicFileWriter fileOperations;

    public RasterImageService(IAtomicFileWriter fileOperations)
    {
        this.fileOperations = fileOperations;
    }

    public GrayscaleImage ResizeGray(RasterPixels source, int width)
    {
        return ResizeGray(source.Pixels, source.Width, source.Height, width);
    }

    public GrayscaleImage ResizeGray(SKBitmap source, int width)
    {
        return ResizeGrayNative(source, width, null);
    }

    public GrayscaleImage ResizeGray(SKBitmap source, int width, float[] destination)
    {
        return ResizeGrayNative(source, width, destination);
    }

    private GrayscaleImage ResizeGrayNative(SKBitmap source, int width, float[]? destination)
    {
        var pixels = BorrowPixels(source, out var swapRedBlue);
        var result = ResizeGray(pixels, source.Width, source.Height, width, swapRedBlue, destination);
        GC.KeepAlive(source);
        return result;
    }

    public ReadOnlySpan<SKColor> BorrowPixels(SKBitmap source, out bool swapRedBlue)
    {
        var byteColour = source.ColorType is SKColorType.Bgra8888 or SKColorType.Rgba8888;
        var unpremultiplied = source.AlphaType is SKAlphaType.Opaque or SKAlphaType.Unpremul;
        var packedPixels = BitConverter.IsLittleEndian && source.RowBytes == source.Width * sizeof(uint);
        var nativeLayout = byteColour && packedPixels;
        if (nativeLayout && unpremultiplied)
        {
            // The caller keeps the bitmap alive until this borrowed span is consumed.
            swapRedBlue = source.ColorType == SKColorType.Rgba8888;
            return MemoryMarshal.Cast<byte, SKColor>(source.GetPixelSpan());
        }

        swapRedBlue = false;
        return source.Pixels;
    }

    public RasterDimensions ResizeDimensions(int sourceWidth, int sourceHeight, int width)
    {
        var scale = Math.Min(1.0, (double)width / sourceWidth);
        var targetWidth = Math.Max(1, (int)Math.Round(sourceWidth * scale));
        var targetHeight = Math.Max(1, (int)Math.Round(sourceHeight * scale));
        return new RasterDimensions(targetWidth, targetHeight);
    }

    private GrayscaleImage ResizeGray(ReadOnlySpan<SKColor> pixels, int sourceWidth, int sourceHeight, int width,
        bool swapRedBlue = false, float[]? destination = null)
    {
        var size = ResizeDimensions(sourceWidth, sourceHeight, width);
        var targetWidth = size.Width;
        var targetHeight = size.Height;
        var length = checked(targetWidth * targetHeight);
        var output = destination ?? GC.AllocateUninitializedArray<float>(length);
        if (output.Length < length)
        {
            throw new ArgumentException("Grayscale destination is smaller than the resized image.", nameof(destination));
        }

        var columns = ColumnBoundaries(sourceWidth, targetWidth);
        // Sum vertical strips in one streaming pass on coarse levels.
        // At most 257 rows of byte samples fit in each unsigned 16-bit lane.
        var canSum = Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian
            && sourceHeight >= 3L * targetHeight && sourceHeight <= 257L * targetHeight
            && pixels.Length + (long)sourceWidth <= int.MaxValue / 4;
        if (canSum)
        {
            GrayscaleBoxFilter.Resize(pixels, sourceWidth, sourceHeight, columns, targetHeight, swapRedBlue, output);
            return new GrayscaleImage(targetWidth, targetHeight, output);
        }

        for (var y = 0; y < targetHeight; y++)
        {
            var y0 = y * sourceHeight / targetHeight;
            var y1 = (y + 1) * sourceHeight / targetHeight;
            for (var x = 0; x < targetWidth; x++)
            {
                var colour = AveragePixel(pixels, sourceWidth, columns[x], columns[x + 1], y0, y1, swapRedBlue);
                output[y * targetWidth + x] = (.299f * colour.Red + .587f * colour.Green + .114f * colour.Blue) / 255;
            }
        }

        return new GrayscaleImage(targetWidth, targetHeight, output);
    }

    /// <summary>Decodes a source image, including HEIF via macOS Image I/O; the caller owns the returned bitmap.</summary>
    public SKBitmap Decode(string path)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is ".heic" or ".heif")
        {
            return DecodeHeif(path);
        }

        using var codec = SKCodec.Create(path) ?? throw new EchoException($"Cannot decode image: {path}");
        var raw = SKBitmap.Decode(codec) ?? throw new EchoException($"Cannot decode image: {path}");
        var orientation = (int)codec.EncodedOrigin;
        if (orientation == 1)
        {
            return raw;
        }

        using (raw)
        {
            // Skia bitmap properties cross the native boundary. Read them once per image.
            var width = raw.Width;
            var height = raw.Height;
            var sourceStride = raw.RowBytes;
            var swapped = orientation >= 5;
            var output = new SKBitmap(swapped ? height : width, swapped ? width : height);
            var destinationStride = output.RowBytes;
            var packedSource = raw.ColorType is SKColorType.Bgra8888 or SKColorType.Rgba8888;
            var packedOutput = output.ColorType is SKColorType.Bgra8888 or SKColorType.Rgba8888;
            var copyPacked = packedSource && packedOutput && raw.AlphaType == SKAlphaType.Opaque;
            var swapChannels = raw.ColorType != output.ColorType;
            var sourceBytes = raw.GetPixelSpan();
            var destinationBytes = output.GetPixelSpan();
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var dx = x;
                    var dy = y;
                    switch (orientation)
                    {
                        case 2:
                            dx = width - 1 - x;
                            break;
                        case 3:
                            dx = width - 1 - x;
                            dy = height - 1 - y;
                            break;
                        case 4:
                            dy = height - 1 - y;
                            break;
                        case 5:
                            dx = y;
                            dy = x;
                            break;
                        case 6:
                            dx = height - 1 - y;
                            dy = x;
                            break;
                        case 7:
                            dx = height - 1 - y;
                            dy = width - 1 - x;
                            break;
                        case 8:
                            dx = y;
                            dy = width - 1 - x;
                            break;
                    }

                    if (copyPacked)
                    {
                        var source = sourceBytes.Slice(y * sourceStride + x * 4, 4);
                        var destination = destinationBytes.Slice(dy * destinationStride + dx * 4, 4);
                        destination[0] = source[swapChannels ? 2 : 0];
                        destination[1] = source[1];
                        destination[2] = source[swapChannels ? 0 : 2];
                        destination[3] = 255;
                    }
                    else
                    {
                        output.SetPixel(dx, dy, raw.GetPixel(x, y));
                    }
                }
            }

            output.NotifyPixelsChanged();
            return output;
        }
    }

    private SKBitmap DecodeHeif(string path)
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new EchoException("HEIC and HEIF import requires macOS.", 2);
        }

        var pathBytes = Encoding.UTF8.GetBytes(Path.GetFullPath(path));
        using var url = MacImageIo.CFURLCreateFromFileSystemRepresentation(0, pathBytes, pathBytes.Length, 0);
        if (url.IsInvalid)
        {
            throw new EchoException($"Cannot open HEIF image: {path}", 2);
        }

        using var source = MacImageIo.CGImageSourceCreateWithURL(url, 0);
        if (source.IsInvalid)
        {
            throw new EchoException($"Cannot open HEIF image: {path}", 2);
        }

        // Image I/O applies the primary item's orientation at full resolution when no size limit is set.
        using var options = MacImageIo.CreateOrientedImageOptions();
        if (options.IsInvalid)
        {
            throw new EchoException("Cannot configure the macOS HEIF decoder.", 2);
        }

        var index = MacImageIo.CGImageSourceGetPrimaryImageIndex(source);
        using var image = MacImageIo.CGImageSourceCreateThumbnailAtIndex(source, index, options);
        if (image.IsInvalid || !MacImageIo.HasDecodedPixels(image))
        {
            throw new EchoException($"Cannot decode HEIF image: {path}", 2);
        }

        var width = checked((int)MacImageIo.CGImageGetWidth(image));
        var height = checked((int)MacImageIo.CGImageGetHeight(image));
        var bitmap = new SKBitmap();
        try
        {
            var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
            if (!bitmap.TryAllocPixels(info))
            {
                throw new EchoException($"Cannot allocate pixels for HEIF image: {path}", 2);
            }

            using var colourSpace = MacImageIo.CreateSrgbColourSpace();
            const uint alphaNoneSkipLast = 5;
            using var context = MacImageIo.CGBitmapContextCreate(bitmap.GetPixels(), (nuint)width, (nuint)height,
                8, (nuint)bitmap.RowBytes, colourSpace, alphaNoneSkipLast);
            if (context.IsInvalid)
            {
                throw new EchoException($"Cannot render HEIF image: {path}", 2);
            }

            MacImageIo.CGContextDrawImage(context, new MacImageRect(0, 0, width, height), image);
            bitmap.NotifyPixelsChanged();
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    public SKBitmap Resize(SKBitmap source, int width)
    {
        var resized = ResizePixels(source, width);
        var bitmap = new SKBitmap(resized.Width, resized.Height);
        bitmap.Pixels = resized.Pixels;
        return bitmap;
    }

    public RasterPixels ResizePixels(SKBitmap source, int width)
    {
        // Skia image dimensions cross the native boundary.
        var sourceWidth = source.Width;
        var sourceHeight = source.Height;
        var size = ResizeDimensions(sourceWidth, sourceHeight, width);
        var targetWidth = size.Width;
        var targetHeight = size.Height;
        var input = BorrowPixels(source, out var swapRedBlue);
        var output = GC.AllocateUninitializedArray<SKColor>(checked(targetWidth * targetHeight));
        var columns = ColumnBoundaries(sourceWidth, targetWidth);
        for (var y = 0; y < targetHeight; y++)
        {
            var y0 = y * sourceHeight / targetHeight;
            var y1 = (y + 1) * sourceHeight / targetHeight;
            for (var x = 0; x < targetWidth; x++)
            {
                output[y * targetWidth + x] = AveragePixel(input, sourceWidth, columns[x], columns[x + 1], y0, y1, swapRedBlue);
            }
        }

        GC.KeepAlive(source);
        return new RasterPixels(targetWidth, targetHeight, output);
    }

    private int[] ColumnBoundaries(int sourceWidth, int targetWidth)
    {
        var columns = GC.AllocateUninitializedArray<int>(targetWidth + 1);
        for (var x = 0; x <= targetWidth; x++)
        {
            columns[x] = x * sourceWidth / targetWidth;
        }

        return columns;
    }

    private SKColor AveragePixel(ReadOnlySpan<SKColor> pixels, int sourceWidth, int x0, int x1, int y0, int y1, bool swapRedBlue)
    {
        // Full-size images and the common half-size footprint need no division.
        // Preserve the original channel truncation before grayscale conversion.
        if (x1 - x0 == 2 && y1 - y0 == 2)
        {
            var start = y0 * sourceWidth + x0;
            var a = pixels[start];
            var b = pixels[start + 1];
            var c = pixels[start + sourceWidth];
            var d = pixels[start + sourceWidth + 1];
            var r = (byte)((a.Red + b.Red + c.Red + d.Red) >> 2);
            var g = (byte)((a.Green + b.Green + c.Green + d.Green) >> 2);
            var bValue = (byte)((a.Blue + b.Blue + c.Blue + d.Blue) >> 2);
            return swapRedBlue ? new SKColor(bValue, g, r) : new SKColor(r, g, bValue);
        }

        if (x1 - x0 == 1 && y1 - y0 == 1)
        {
            var pixel = pixels[y0 * sourceWidth + x0];
            return swapRedBlue ? new SKColor(pixel.Blue, pixel.Green, pixel.Red) : new SKColor(pixel.Red, pixel.Green, pixel.Blue);
        }

        if (x1 - x0 + (y1 - y0) == 3)
        {
            var a = pixels[y0 * sourceWidth + x0];
            var b = pixels[(y1 - 1) * sourceWidth + x1 - 1];
            var r = (byte)((a.Red + b.Red) >> 1);
            var g = (byte)((a.Green + b.Green) >> 1);
            var bValue = (byte)((a.Blue + b.Blue) >> 1);
            return swapRedBlue ? new SKColor(bValue, g, r) : new SKColor(r, g, bValue);
        }

        long red = 0;
        long green = 0;
        long blue = 0;
        var count = (x1 - x0) * (y1 - y0);
        for (var y = y0; y < y1; y++)
        {
            var row = pixels.Slice(y * sourceWidth + x0, x1 - x0);
            foreach (var colour in row)
            {
                red += colour.Red;
                green += colour.Green;
                blue += colour.Blue;
            }
        }

        return new SKColor((byte)((swapRedBlue ? blue : red) / count), (byte)(green / count),
            (byte)((swapRedBlue ? red : blue) / count));
    }

    public string? Save(SKBitmap bitmap, string path, SKEncodedImageFormat format, int quality = 92)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality);
        return fileOperations.AtomicWrite(path, data.SaveTo);
    }

    public float[] Gray(SKBitmap bitmap)
    {
        var pixels = BorrowPixels(bitmap, out var swapRedBlue);
        var result = new float[pixels.Length];
        for (var i = 0; i < result.Length; i++)
        {
            var colour = pixels[i];
            var red = swapRedBlue ? colour.Blue : colour.Red;
            var blue = swapRedBlue ? colour.Red : colour.Blue;
            result[i] = (.299f * red + .587f * colour.Green + .114f * blue) / 255;
        }

        GC.KeepAlive(bitmap);
        return result;
    }

    public float Sample(float[] pixels, int width, int height, double x, double y)
    {
        return new GrayscaleSampler(pixels, width, height).Sample(x, y);
    }
}
