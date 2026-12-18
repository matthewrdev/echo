using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Texturing.Charts;

namespace Echo.Texturing.Adaptive;

// Repeated geodesic searches and camera projections need indexed reads in
// arbitrary face order. Snapshot the paged records once for the partition.
internal sealed class ChartSurface
{
    public ChartSurface(TextureChartGeometry geometry, CancellationToken cancellation)
    {
        Centres = geometry.Centres.ToArray();
        Normals = geometry.Normals.ToArray();
        Areas = geometry.Areas.ToArray();
        Neighbours = geometry.Neighbours.ToArray();
        Points = geometry.Points.ToArray();
        Faces = new SurfaceTriangleVertices[Centres.Length];
        Lengths = new double[Neighbours.Length];
        var reader = new SurfaceGeometryReader(geometry.Surface);
        var index = 0;
        foreach (var face in reader.EnumerateFaces(cancellation))
        {
            Faces[index] = face;
            for (var corner = 0; corner < 3; corner++)
            {
                Lengths[3 * index + corner] = (Points[face[corner]] - Points[face[(corner + 1) % 3]]).Length;
            }

            index++;
        }
    }

    public V3[] Points
    {
        get;
    }
    public SurfaceTriangleVertices[] Faces
    {
        get;
    }
    public V3[] Centres
    {
        get;
    }
    public V3[] Normals
    {
        get;
    }
    public double[] Areas
    {
        get;
    }
    public int[] Neighbours
    {
        get;
    }
    public double[] Lengths
    {
        get;
    }
    public int Count => Faces.Length;

    public TextureChartUnion Components(int[]? labels, CancellationToken cancellation)
    {
        var components = new TextureChartUnion(Count);
        for (var face = 0; face < Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var edge = face * 3; edge < face * 3 + 3; edge++)
            {
                var other = Neighbours[edge];
                if (other > face && (labels == null || labels[other] == labels[face]))
                {
                    components.Join(face, other);
                }
            }
        }

        return components;
    }
}
