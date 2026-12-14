using Echo.Models;

namespace Echo.SceneSemantics;

/// <summary>Floating-point vegetation, rock and sky probabilities for one photograph.</summary>
public sealed class SemanticProbabilityPlanes
{
    public SemanticProbabilityPlanes(int width, int height)
    {
        Width = width;
        Height = height;
        var count = checked(width * height);
        Vegetation = new float[count];
        Rock = new float[count];
        Sky = new float[count];
    }

    public int Width
    {
        get;
    }

    public int Height
    {
        get;
    }

    public float[] Vegetation
    {
        get;
    }

    public float[] Rock
    {
        get;
    }

    public float[] Sky
    {
        get;
    }

    /// <summary>
    /// Raises rock from a whole-photograph pass. Close-up tiles lose the context that makes a
    /// cliff read as "mountain" and can call it wall or leave it uncertain; the whole-photo pass
    /// keeps that context. Vegetation and sky stay from the finer tiles so coarse labels never
    /// spread across material boundaries.
    /// </summary>
    public void MergeContextRock(SemanticMap context)
    {
        var valid = context.Width > 1 && context.Height > 1 && context.Rock.Length == context.Width * context.Height;
        if (!valid)
        {
            throw new ArgumentException("The context map must contain rock probabilities.", nameof(context));
        }

        for (var y = 0; y < Height; y++)
        {
            var v = (y + .5) / Height;
            for (var x = 0; x < Width; x++)
            {
                var index = y * Width + x;
                var u = (x + .5) / Width;
                var contextRock = SampleBilinear(context, context.Rock, u, v);
                var available = Math.Max(0, 1 - Vegetation[index] - Sky[index]);
                Rock[index] = Math.Min(available, Math.Max(Rock[index], contextRock));
            }
        }
    }

    public void PopulateFrom(SemanticMap context)
    {
        for (var y = 0; y < Height; y++)
        {
            var v = (y + .5) / Height;
            for (var x = 0; x < Width; x++)
            {
                var u = (x + .5) / Width;
                var index = y * Width + x;
                Sky[index] = SampleBilinear(context, context.Sky, u, v);
                Vegetation[index] = SampleBilinear(context, context.Vegetation, u, v);
                Rock[index] = SampleBilinear(context, context.Rock, u, v);
            }
        }
    }

    public SemanticMap ToMap(string imageId)
    {
        var count = Vegetation.Length;
        var map = new SemanticMap
        {
            ImageId = imageId,
            Width = Width,
            Height = Height,
            Vegetation = new byte[count],
            Rock = new byte[count],
            Sky = new byte[count]
        };
        for (var index = 0; index < count; index++)
        {
            map.Vegetation[index] = Quantize(Vegetation[index]);
            map.Rock[index] = Quantize(Rock[index]);
            map.Sky[index] = Quantize(Sky[index]);
        }

        return map;
    }

    private float SampleBilinear(SemanticMap map, byte[] values, double u, double v)
    {
        var x = Math.Clamp(u * map.Width - .5, 0, map.Width - 1);
        var y = Math.Clamp(v * map.Height - .5, 0, map.Height - 1);
        var left = Math.Min((int)x, map.Width - 2);
        var top = Math.Min((int)y, map.Height - 2);
        var fx = x - left;
        var fy = y - top;
        var first = top * map.Width + left;
        var upper = values[first] * (1 - fx) + values[first + 1] * fx;
        var lower = values[first + map.Width] * (1 - fx) + values[first + map.Width + 1] * fx;
        return (float)((upper * (1 - fy) + lower * fy) / 255);
    }

    private byte Quantize(float probability)
    {
        return (byte)Math.Round(255 * Math.Clamp(probability, 0f, 1f));
    }
}
