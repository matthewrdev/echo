using System.Runtime.CompilerServices;
using Echo.Geometry;

namespace Echo.Simplification;

[InlineArray(10)]
internal struct Quadric
{
    private double first;

    public Quadric(V3 normal, V3 origin, double weight)
    {
        ReadOnlySpan<double> plane = [normal.X, normal.Y, normal.Z, -normal.Dot(origin)];
        this = default;
        var index = 0;
        for (var row = 0; row < 4; row++)
        {
            var weighted = weight * plane[row];
            for (var column = row; column < 4; column++)
            {
                this[index++] = weighted * plane[column];
            }
        }
    }
}
