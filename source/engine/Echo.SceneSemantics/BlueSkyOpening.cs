using SkiaSharp;

namespace Echo.SceneSemantics;

internal static class BlueSkyOpening
{
    // A small sky cutout can be too narrow for the high confidence palette.
    // Learn its colour from model-supported pixels along the image border.
    public static void Recover(int width, int height, SKColor[] colours, byte[] spread, float[] probability, byte[] result, bool swapRedBlue, SkyElevation horizon, CancellationToken cancellation)
    {
        var count = width * height;
        var right = width - 1;
        var bottom = count - width;
        bool[]? seen = null;
        List<int>? region = null;
        for (var x = 0; x < width; x++)
        {
            Visit(x);
            Visit(bottom + x);
        }

        for (var start = width; start < bottom; start += width)
        {
            Visit(start);
            Visit(start + right);
        }

        void Visit(int start)
        {
            if (probability[start] < .75f || spread[start] > 12)
            {
                return;
            }

            if (!horizon.Allows(start))
            {
                return;
            }

            var seed = colours[start];
            var red = swapRedBlue ? seed.Blue : seed.Red;
            var blue = swapRedBlue ? seed.Red : seed.Blue;
            var saturated = blue >= 140 && blue - seed.Green >= 25;
            if (!saturated || seed.Green - red < 20)
            {
                return;
            }

            seen ??= new bool[count];
            if (seen[start])
            {
                return;
            }

            region ??= new List<int>();
            region.Clear();
            seen[start] = true;
            region.Add(start);
            var supported = 0;
            var perimeter = 0;
            for (var j = 0; j < region.Count; j++)
            {
                if ((j & 1023) == 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                }

                var i = region[j];
                var x = i % width;
                if (probability[i] >= .75f)
                {
                    supported++;
                }

                var side = x == 0 || x == right;
                var end = i < width || i >= bottom;
                if (side || end)
                {
                    perimeter++;
                }

                if (x > 0)
                {
                    Add(i - 1, seed);
                }

                if (x < right)
                {
                    Add(i + 1, seed);
                }

                if (i >= width)
                {
                    Add(i - width, seed);
                }

                if (i < bottom)
                {
                    Add(i + width, seed);
                }
            }

            if (supported < 12 || perimeter < 5)
            {
                return;
            }

            foreach (var cell in region)
            {
                result[cell] = Math.Max(result[cell], (byte)220);
            }
        }

        void Add(int i, SKColor seed)
        {
            if (seen![i] || spread[i] > 16)
            {
                return;
            }

            var sample = colours[i];
            int dr = seed.Red - sample.Red;
            int dg = seed.Green - sample.Green;
            int db = seed.Blue - sample.Blue;
            var distance = dr * dr + dg * dg + db * db;
            if (distance > 32 * 32 || probability[i] < .15f)
            {
                return;
            }

            if (!horizon.Allows(i))
            {
                return;
            }

            seen[i] = true;
            region!.Add(i);
        }
    }
}
