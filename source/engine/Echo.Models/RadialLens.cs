namespace Echo.Models;

/// <summary>Forward radial distortion in normalised camera coordinates.</summary>
public readonly record struct RadialLens(double K1, double K2)
{
    public double Scale(double radiusSquared) => 1 + radiusSquared * (K1 + K2 * radiusSquared);

    public double MaximumScale(double limit)
    {
        var maximum = Math.Max(1, Scale(limit));
        if (K2 < 0)
        {
            maximum = Math.Max(maximum, Scale(Math.Clamp(-K1 / (2 * K2), 0, limit)));
        }

        return maximum;
    }

    public bool IsPlausible(double limit)
    {
        // Bound magnification and reject any radial fold within the frame.
        var minimum = Math.Min(1, Scale(limit));
        var slope = Math.Min(1, 1 + limit * (3 * K1 + 5 * K2 * limit));
        if (K2 > 0)
        {
            minimum = Math.Min(minimum, Scale(Math.Clamp(-K1 / (2 * K2), 0, limit)));
            var vertex = Math.Clamp(-3 * K1 / (10 * K2), 0, limit);
            slope = Math.Min(slope, 1 + vertex * (3 * K1 + 5 * K2 * vertex));
        }

        var bounded = minimum >= .9 && MaximumScale(limit) <= 1.1;
        return bounded && slope > .5;
    }
}
