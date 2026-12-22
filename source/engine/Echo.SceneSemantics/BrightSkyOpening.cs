using SkiaSharp;

namespace Echo.SceneSemantics;

internal static class BrightSkyOpening
{
    // An overexposed corner can contain too few seeds to estimate the sky palette.
    // Accept only connected highlights touching an image edge with model support.
    public static void Recover(int width, int height, SKColor[] colours, byte[] spread, float[] probability, byte[] result, CancellationToken cancellation)
    {
        var count = width * height;
        var top = height - 1;
        var right = width - 1;
        bool[]? seen = null;
        List<int>? region = null;
        for (var x = 0; x < width; x++)
        {
            Visit(x);
            Visit(top * width + x);
        }

        for (var y = 1; y < top; y++)
        {
            Visit(y * width);
            Visit(y * width + right);
        }

        void Visit(int seed)
        {
            if (probability[seed] < .75f || !Highlight(seed))
            {
                return;
            }

            seen ??= new bool[count];
            if (seen[seed])
            {
                return;
            }

            region ??= new List<int>();
            region.Clear();
            seen[seed] = true;
            region.Add(seed);
            var supported = 0;
            for (var j = 0; j < region.Count; j++)
            {
                if ((j & 1023) == 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                }

                var i = region[j];
                if (probability[i] >= .75f)
                {
                    supported++;
                }

                var x = i % width;
                if (x > 0)
                {
                    Add(i - 1);
                }
                if (x < right)
                {
                    Add(i + 1);
                }
                if (i >= width)
                {
                    Add(i - width);
                }
                if (i < top * width)
                {
                    Add(i + width);
                }
            }

            if (supported < 12)
            {
                return;
            }

            foreach (var cell in region)
            {
                result[cell] = Math.Max(result[cell], (byte)220);
            }
        }

        void Add(int i)
        {
            var candidate = !seen![i] && probability[i] >= .2f;
            if (!candidate || !Highlight(i))
            {
                return;
            }

            seen[i] = true;
            region!.Add(i);
        }

        bool Highlight(int i)
        {
            var sample = colours[i];
            var minimum = Math.Min(sample.Green, Math.Min(sample.Red, sample.Blue));
            return minimum >= 240 && spread[i] <= 12;
        }
    }
}
