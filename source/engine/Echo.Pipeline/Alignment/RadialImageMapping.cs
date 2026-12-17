using Echo.Models;
using SkiaSharp;

namespace Echo.Pipeline.Alignment;

internal static class RadialImageMapping
{
    internal static RadialSample[] Prepare(LensCalibration calibration, CancellationToken cancellation)
    {
        var samples = GC.AllocateUninitializedArray<RadialSample>(checked(calibration.Width * calibration.Height));
        for (var row = 0; row < calibration.Height; row++)
        {
            cancellation.ThrowIfCancellationRequested();
            var y = (row + .5 - calibration.Height * .5) / calibration.RectifiedFocalPixels;
            for (var col = 0; col < calibration.Width; col++)
            {
                samples[row * calibration.Width + col] = Sample(calibration, col, y);
            }
        }

        return samples;
    }

    private static RadialSample Sample(LensCalibration calibration, int col, double y)
    {
        var width = calibration.Width;
        var height = calibration.Height;
        var focal = calibration.RectifiedFocalPixels;
        var x = (col + .5 - width * .5) / focal;
        var scale = calibration.FocalPixels * calibration.Lens.Scale(x * x + y * y);
        var u = Math.Clamp(x * scale + width * .5 - .5, 0, width - 1);
        var v = Math.Clamp(y * scale + height * .5 - .5, 0, height - 1);
        var left = Math.Min((int)u, width - 2);
        var top = Math.Min((int)v, height - 2);
        var dx = u - left;
        var dy = v - top;
        return new RadialSample(left, top, dx, dy);
    }

    internal static SKBitmap Remap(SKBitmap source, LensCalibration calibration, CancellationToken cancellation, RadialSample[]? mapping = null)
    {
        var width = calibration.Width;
        var height = calibration.Height;
        var dimensionsMatch = source.Width == width && source.Height == height;
        if (!dimensionsMatch || source.BytesPerPixel != 4)
        {
            throw new EchoException("Unexpected dimensions or pixel format for lens rectification.");
        }

        var output = new SKBitmap(source.Info);
        try
        {
            var inputStride = source.RowBytes;
            var outputStride = output.RowBytes;
            var input = source.GetPixelSpan();
            var result = output.GetPixelSpan();
            var focal = calibration.RectifiedFocalPixels;
            for (var row = 0; row < height; row++)
            {
                cancellation.ThrowIfCancellationRequested();
                var y = (row + .5 - height * .5) / focal;
                for (var col = 0; col < width; col++)
                {
                    var sample = mapping == null ? Sample(calibration, col, y) : mapping[row * width + col];
                    var dx = sample.Dx;
                    var dy = sample.Dy;
                    var offset = sample.Top * inputStride + sample.Left * 4;
                    var target = row * outputStride + col * 4;
                    for (var channel = 0; channel < 4; channel++)
                    {
                        var a = offset + channel;
                        var b = a + inputStride;
                        var upper = input[a] + dx * (input[a + 4] - input[a]);
                        var lower = input[b] + dx * (input[b + 4] - input[b]);
                        result[target + channel] = (byte)(upper + dy * (lower - upper) + .5);
                    }
                }
            }

            GC.KeepAlive(source);
            return output;
        }
        catch
        {
            output.Dispose();
            throw;
        }
    }
}
