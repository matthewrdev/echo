using System.Runtime.CompilerServices;

namespace Echo.Optimization;

/// <summary>Per-point 3×3 normal matrix, three-vector and 3×3 inverse, in that order.</summary>
[InlineArray(21)]
internal struct PointSystem
{
    private double element;
}
