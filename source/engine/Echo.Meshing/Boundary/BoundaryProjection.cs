using Echo.Geometry;

namespace Echo.Meshing.Boundary;

internal readonly record struct BoundaryProjection(V3 Origin, V3 Right, V3 Up, double Span)
{
    public BoundaryProjection Tilt(double angle) =>
        this with
        {
            Up = Up * Math.Cos(angle) + Right.Cross(Up) * Math.Sin(angle)
        };
}
