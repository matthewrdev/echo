using SkiaSharp;

namespace Echo.SceneSemantics;

// One colour distribution per camera. Neither histogram is shared between exposures.
internal sealed class PhotoSkyColours
{
    private const int Stride = 34;
    private const int Plane = Stride * Stride;
    private readonly int[] sky = new int[Stride * Plane];
    private readonly int[] foreground = new int[Stride * Plane];
    private readonly int count;

    public PhotoSkyColours(SKColor[] samples, float[] probabilities, byte[] spread, CancellationToken cancellation)
    {
        for (var i = 0; i < samples.Length; i++)
        {
            if ((i & 4095) == 0)
            {
                cancellation.ThrowIfCancellationRequested();
            }

            if (probabilities[i] > .99f && spread[i] <= 10)
            {
                sky[Bin(samples[i])]++;
                count++;
            }
            else if (probabilities[i] < .01f)
            {
                foreground[Bin(samples[i])]++;
            }
        }
    }

    private int Bin(SKColor pixel)
    {
        // A one-bin halo avoids treating black and white as adjacent.
        return (1 + (pixel.Red >> 3)) * Plane + (1 + (pixel.Green >> 3)) * Stride + 1 + (pixel.Blue >> 3);
    }

    public bool HasSky => count >= 64;

    public bool MatchesSky(SKColor sample)
    {
        Support(sample, out var positive, out var negative);
        return positive > 4 * (negative + 16);
    }

    private void Support(SKColor sample, out int positive, out int negative)
    {
        // Sum a separable [1,2,1] kernel only where the boundary needs it.
        var key = Bin(sample);
        positive = 0;
        negative = 0;
        for (var r = -1; r <= 1; r++)
        {
            for (var g = -1; g <= 1; g++)
            {
                var i = key + r * Plane + g * Stride;
                var weight = (2 - Math.Abs(r)) * (2 - Math.Abs(g));
                positive += weight * (sky[i - 1] + 2 * sky[i] + sky[i + 1]);
                negative += weight * (foreground[i - 1] + 2 * foreground[i] + foreground[i + 1]);
            }
        }
    }

    public float Refine(SKColor sample, float local, float network)
    {
        if (!HasSky)
        {
            return local < .95f ? Math.Min(local, .6f) : local;
        }

        if (local < .2f || local >= .99f)
        {
            return local;
        }

        Support(sample, out var positive, out var negative);
        if (local < .95f && negative > 4 * (positive + 16))
        {
            return Math.Min(local, .6f);
        }

        var supportedSky = positive >= 80 && positive > 4 * (negative + 16);
        if (network > .025f && supportedSky)
        {
            return Math.Min(local + .15f, .989f);
        }

        return local;
    }
}
