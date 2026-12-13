using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Meshing.Repair;

public static class SurfaceInferredRegions
{
    public static Surface Capture(Surface source, int firstFace, CancellationToken cancellation, WorkBuffers? work = null)
    {
        var result = work?.Surface() ?? new Surface();
        var reader = new SurfaceGeometryReader(source);
        var writer = new SurfaceGeometryWriter(result);
        var vertices = new Dictionary<int, int>();
        Span<int> mapped = stackalloc int[3];
        for (var index = firstFace; index < source.Faces.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = reader.Face(index);
            for (var corner = 0; corner < 3; corner++)
            {
                var vertex = face[corner];
                if (!vertices.TryGetValue(vertex, out var id))
                {
                    id = writer.AddVertex(reader.Vertex(vertex));
                    vertices[vertex] = id;
                }

                mapped[corner] = id;
            }

            writer.AddFace(new SurfaceTriangleVertices(mapped[0], mapped[1], mapped[2]));
        }

        return result;
    }

    public static bool[] ClassifyFaces(Surface surface, Surface inferred, double tolerance,
        CancellationToken cancellation, WorkBuffers? work = null)
    {
        var result = new bool[surface.Faces.Count];
        if (inferred.Faces.Count == 0)
        {
            return result;
        }

        using var index = new SurfaceTriangleIndex(inferred, cancellation, work);
        var reader = new SurfaceGeometryReader(surface);
        for (var face = 0; face < surface.Faces.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            var triangle = reader.Triangle(reader.Face(face));
            var centre = (triangle.A + triangle.B + triangle.C) / 3;
            var nearest = index.Nearest(centre, tolerance);
            if (nearest.Normal.Length < .5)
            {
                continue;
            }

            // Interior samples avoid labelling measured faces merely because
            // they share an edge with the inferred region.
            result[face] = index.Nearest((triangle.A + centre) * .5, tolerance).Normal.Length > .5
                && index.Nearest((triangle.B + centre) * .5, tolerance).Normal.Length > .5
                && index.Nearest((triangle.C + centre) * .5, tolerance).Normal.Length > .5;
        }

        return result;
    }

    public static IReadOnlyList<bool> PreserveGeometry(Surface surface, IReadOnlyList<bool> vegetation, Surface inferred,
        double tolerance, CancellationToken cancellation, WorkBuffers? work = null)
    {
        var result = new bool[vegetation.Count];
        for (var vertex = 0; vertex < vegetation.Count; vertex++)
        {
            result[vertex] = vegetation[vertex];
        }
        var faces = ClassifyFaces(surface, inferred, tolerance, cancellation, work);
        var reader = new SurfaceGeometryReader(surface);
        for (var index = 0; index < faces.Length; index++)
        {
            if (!faces[index])
            {
                continue;
            }

            var face = reader.Face(index);
            result[face.A] = false;
            result[face.B] = false;
            result[face.C] = false;
        }

        return result;
    }
}
