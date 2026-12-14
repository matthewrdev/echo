using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Pages;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Simplification;

internal static class SimplificationGeometry
{
    public static IEnumerable<V3> Vertices(Surface mesh)
    {
        if (mesh.Vertices is RecordListView<V3, double[]> view)
        {
            foreach (var point in view.Records)
            {
                yield return point;
            }

            yield break;
        }

        if (mesh.Vertices is not PagedList<double[]> paged)
        {
            foreach (var vertex in mesh.Vertices)
            {
                yield return new V3(vertex);
            }

            yield break;
        }

        using var values = new PooledBuffer<V3>(4096);
        var codec = new PositionRecordCodec();
        for (var start = 0; start < paged.Count; start += values.Count)
        {
            var count = Math.Min(values.Count, paged.Count - start);
            paged.ReadRange(start, values.Span[..count], codec);
            for (var index = 0; index < count; index++)
            {
                yield return values[index];
            }
        }
    }

    public static IEnumerable<FaceVertices> Faces(Surface mesh)
    {
        if (mesh.Faces is RecordListView<FaceVertices, int[]> view)
        {
            foreach (var face in view.Records)
            {
                yield return face;
            }

            yield break;
        }

        if (mesh.Faces is not PagedList<int[]> paged)
        {
            foreach (var face in mesh.Faces)
            {
                yield return new FaceVertices(face[0], face[1], face[2]);
            }

            yield break;
        }

        using var values = new PooledBuffer<FaceVertices>(4096);
        var codec = new FaceVerticesCodec();
        for (var start = 0; start < paged.Count; start += values.Count)
        {
            var count = Math.Min(values.Count, paged.Count - start);
            paged.ReadRange(start, values.Span[..count], codec);
            for (var index = 0; index < count; index++)
            {
                yield return values[index];
            }
        }
    }

    public static V3 Vertex(Surface mesh, int index, PositionRecordCodec codec)
    {
        if (mesh.Vertices is PagedList<double[]> paged)
        {
            Span<V3> point = stackalloc V3[1];
            paged.ReadRange(index, point, codec);
            return point[0];
        }

        if (mesh.Vertices is RecordListView<V3, double[]> view)
        {
            return view.Records[index];
        }

        return new V3(mesh.Vertices[index]);
    }

    public static Surface ValidationSurface(WorkBuffers? work, out IList<V3> positions, out IList<FaceVertices> faces)
    {
        positions = work?.List(new PositionRecordCodec()) ?? new List<V3>();
        faces = work?.List(new FaceVerticesCodec()) ?? new List<FaceVertices>();
        return new Surface
        {
            Vertices = new RecordListView<V3, double[]>(positions, point => point.Array),
            Faces = new RecordListView<FaceVertices, int[]>(faces, face => [face.A, face.B, face.C])
        };
    }

    public static void AddVertex(Surface mesh, V3 point, PositionRecordCodec codec)
    {
        if (mesh.Vertices is PagedList<double[]> paged)
        {
            paged.AddRecord(point, codec);
        }
        else if (mesh.Vertices is RecordListView<V3, double[]> view)
        {
            view.Records.Add(point);
        }
        else
        {
            mesh.Vertices.Add(point.Array);
        }
    }

    public static void AddFace(Surface mesh, FaceVertices face, FaceVerticesCodec codec)
    {
        if (mesh.Faces is PagedList<int[]> paged)
        {
            paged.AddRecord(face, codec);
        }
        else if (mesh.Faces is RecordListView<FaceVertices, int[]> view)
        {
            view.Records.Add(face);
        }
        else
        {
            mesh.Faces.Add([face.A, face.B, face.C]);
        }
    }

    public static Surface Copy(Surface source, WorkBuffers? work, CancellationToken cancellation)
    {
        var result = work?.Surface() ?? new Surface();
        var vertices = result.Vertices as PagedList<double[]>;
        var faces = result.Faces as PagedList<int[]>;
        var positionCodec = new PositionRecordCodec();
        var faceCodec = new FaceVerticesCodec();
        foreach (var point in Vertices(source))
        {
            cancellation.ThrowIfCancellationRequested();
            if (vertices == null)
            {
                result.Vertices.Add([point.X, point.Y, point.Z]);
            }
            else
            {
                vertices.AddRecord(point, positionCodec);
            }
        }

        foreach (var face in Faces(source))
        {
            cancellation.ThrowIfCancellationRequested();
            if (faces == null)
            {
                result.Faces.Add([face.A, face.B, face.C]);
            }
            else
            {
                faces.AddRecord(face, faceCodec);
            }
        }

        return result;
    }

    public static bool PreservesUvOrientation(IList<double[]> uvs, ReadOnlySpan<int> textureVertices,
        FaceVertices face, int a, int b, int replacement)
    {
        static double Area(double[] p, double[] q, double[] r) =>
            (q[0] - p[0]) * (r[1] - p[1]) - (q[1] - p[1]) * (r[0] - p[0]);

        Span<int> next = stackalloc int[3];
        for (var corner = 0; corner < 3; corner++)
        {
            var vertex = face[corner];
            next[corner] = vertex == a || vertex == b ? replacement : textureVertices[vertex];
        }

        var before = Area(uvs[textureVertices[face[0]]], uvs[textureVertices[face[1]]], uvs[textureVertices[face[2]]]);
        var after = Area(uvs[next[0]], uvs[next[1]], uvs[next[2]]);
        return Math.Abs(before) < 1e-15 || Math.Abs(after) >= 1e-15 && Math.Sign(before) == Math.Sign(after);
    }
}
