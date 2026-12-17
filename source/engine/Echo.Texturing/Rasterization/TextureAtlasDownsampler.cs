using SkiaSharp;

namespace Echo.Texturing.Rasterization;

internal static class TextureAtlasDownsampler
{
    // Exact 2x2 area filtering in linear light, before JPEG compression. Chart
    // padding was reserved on the coarsest atlas grid, so a reduction footprint
    // cannot straddle the painted interiors of unrelated islands.
    public static SKBitmap Half(SKBitmap source, CancellationToken cancellation, TextureTransferTables? tables = null)
    {
        var byteColour = source.ColorType is SKColorType.Bgra8888 or SKColorType.Rgba8888;
        var packed = source.RowBytes == source.Width * 4;
        var evenDimensions = source.Width % 2 == 0 && source.Height % 2 == 0;
        var supportedPixels = byteColour && packed;
        if (!supportedPixels || !evenDimensions)
        {
            throw new ArgumentException("Expected an even-sized packed RGBA/BGRA atlas.", nameof(source));
        }

        var colours = tables ?? new TextureTransferTables();
        var result = new SKBitmap(source.Width / 2, source.Height / 2, source.ColorType, SKAlphaType.Opaque);
        try
        {
            var width = result.Width;
            var height = result.Height;
            var stride = source.RowBytes;
            var outputStride = result.RowBytes;
            var options = new ParallelOptions
            {
                MaxDegreeOfParallelism = Echo.Resources.ResourceSizing.Workers(height, minimumItems: 64),
                CancellationToken = cancellation
            };
            Parallel.For(0, height, options, y =>
            {
                var input = source.GetPixelSpan();
                var output = result.GetPixelSpan();
                var decode = colours.Decode;
                var encode = colours.Encode;
                for (var x = 0; x < width; x++)
                {
                    var top = y * 2 * stride + x * 8;
                    var bottom = top + stride;
                    var target = y * outputStride + x * 4;
                    for (var channel = 0; channel < 3; channel++)
                    {
                        var average = (decode[input[top + channel]] + decode[input[top + 4 + channel]]
                            + decode[input[bottom + channel]] + decode[input[bottom + 4 + channel]]) * .25;
                        output[target + channel] = encode[Math.Clamp((int)Math.Round(average * 65535), 0, 65535)];
                    }

                    output[target + 3] = 255;
                }
            });

            GC.KeepAlive(source);
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }
}
