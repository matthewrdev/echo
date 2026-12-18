using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Echo.Geometry;

namespace Echo.Simplification;

internal struct Vertex
{
    private Quadric quadric;

    public V3 Position
    {
        get; set;
    }
    public int Id
    {
        get; init;
    }
    public double this[int coefficient]
    {
        readonly get => quadric[SymmetricIndex(coefficient)];
        set => quadric[SymmetricIndex(coefficient)] = value;
    }

    public void Accumulate(in Quadric other)
    {
        // Each lane updates a different coefficient. Plane contributions
        // still accumulate in face order with no horizontal reduction.
        if (Vector128.IsHardwareAccelerated)
        {
            Span<double> destination = quadric;
            ReadOnlySpan<double> source = other;
            var sums = MemoryMarshal.Cast<double, Vector128<double>>(destination);
            var terms = MemoryMarshal.Cast<double, Vector128<double>>(source);
            for (var pair = 0; pair < sums.Length; pair++)
            {
                sums[pair] += terms[pair];
            }

            return;
        }

        for (var index = 0; index < 10; index++)
        {
            quadric[index] += other[index];
        }
    }

    public void MergePlanes(in Vertex other)
    {
        PlaneCount += other.PlaneCount;
        Accumulate(other.quadric);
    }

    private readonly int SymmetricIndex(int coefficient)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(coefficient);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(coefficient, 15);
        var row = coefficient / 4;
        var column = coefficient % 4;
        var first = Math.Min(row, column);
        var second = Math.Max(row, column);
        return first * 4 - first * (first + 1) / 2 + second;
    }

    public int PlaneCount
    {
        get; set;
    }
    public int Revision
    {
        get; set;
    }
    public bool Removed
    {
        get; set;
    }
}
