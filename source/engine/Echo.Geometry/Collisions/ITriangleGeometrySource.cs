namespace Echo.Geometry;

// Face identities remain stable while vertices move or faces are removed.
public interface ITriangleGeometrySource
{
    int Count
    {
        get;
    }
    TriangleGeometry? Read(int face);
}
