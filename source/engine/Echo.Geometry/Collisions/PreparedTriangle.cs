namespace Echo.Geometry;

public readonly struct PreparedTriangle
{
    public PreparedTriangle(TriangleGeometry geometry)
    {
        Geometry = geometry;
        AB = geometry.B - geometry.A;
        AC = geometry.C - geometry.A;
        var normal = AB.Cross(AC);
        AreaScale = normal.Length;
        Normal = normal / Math.Max(AreaScale, 1e-15);
    }

    public TriangleGeometry Geometry
    {
        get;
    }
    public V3 AB
    {
        get;
    }
    public V3 AC
    {
        get;
    }
    public double AreaScale
    {
        get;
    }
    public V3 Normal
    {
        get;
    }
}
