using System.Buffers.Binary;
using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Pages;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.SurfaceCompletion;

public static class OrientedSurfaceSamples
{
    public static OrientedSurfaceSample[] Build(Surface mesh, ReconstructionScene scene, CancellationToken cancellation)
    {
        var records = BuildRecords(mesh, scene, cancellation);
        var samples = new OrientedSurfaceSample[records.Count];
        for (var index = 0; index < records.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            samples[index] = records[index];
        }

        return samples;
    }

    public static IReadOnlyList<OrientedSurfaceSample> BuildRecords(Surface mesh, ReconstructionScene scene, CancellationToken cancellation,
        WorkBuffers? work = null, double? interiorSampleEdgeThreshold = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (interiorSampleEdgeThreshold.HasValue)
        {
            var invalidDistance = !(interiorSampleEdgeThreshold.Value > 0) || !double.IsFinite(interiorSampleEdgeThreshold.Value);
            if (invalidDistance)
            {
                throw new ArgumentOutOfRangeException(nameof(interiorSampleEdgeThreshold));
            }
        }

        if (mesh.SourceImages.Count != mesh.Faces.Count)
        {
            throw new EchoException("Surface completion requires a verified photograph for each input face.", 5);
        }

        var cameras = new Dictionary<string, V3>(scene.Cameras.Count);
        foreach (var camera in scene.Cameras)
        {
            cameras.Add(camera.ImageId, new V3(camera.Centre));
        }

        var positionCodec = new Vector3RecordCodec();
        using var scratch = work?.CreateScope(preferResident: true);
        var normals = new BinaryHashIndex<V3, V3>(mesh.Vertices.Count, new Vector3RecordCodec(), new Vector3RecordCodec(), scratch, cancellation);
        for (var index = 0; index < mesh.Faces.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var triangle = ReadTriangle(mesh, index, positionCodec);
            var a = triangle.A;
            var b = triangle.B;
            var c = triangle.C;
            if (!cameras.TryGetValue(mesh.SourceImages[index], out var camera))
            {
                throw new EchoException("A surface photograph has no reconstructed camera.", 5);
            }

            if (interiorSampleEdgeThreshold.HasValue)
            {
                SampleTriangle(normals, a, b, c, camera, interiorSampleEdgeThreshold.Value, cancellation);
            }
            else
            {
                AccumulateTriangle(normals, a, b, c, camera);
            }
        }

        IList<OrientedSurfaceSample> samples = work?.List(new OrientedSurfaceSampleCodec()) ?? new List<OrientedSurfaceSample>();
        foreach (var entry in normals)
        {
            cancellation.ThrowIfCancellationRequested();
            if (entry.Value.Length > 1e-12)
            {
                samples.Add(new OrientedSurfaceSample(entry.Key, entry.Value.Unit));
            }
        }

        return (IReadOnlyList<OrientedSurfaceSample>)samples;
    }

    private static TriangleGeometry ReadTriangle(Surface mesh, int index, Vector3RecordCodec positions)
    {
        if (mesh.Faces is PagedList<int[]> faces)
        {
            Span<byte> record = stackalloc byte[12];
            faces.ReadEncodedRecords(index, record);
            return new TriangleGeometry(
                ReadVertex(mesh, BinaryPrimitives.ReadInt32LittleEndian(record), positions),
                ReadVertex(mesh, BinaryPrimitives.ReadInt32LittleEndian(record[4..]), positions),
                ReadVertex(mesh, BinaryPrimitives.ReadInt32LittleEndian(record[8..]), positions));
        }

        var face = mesh.Faces[index];
        return new TriangleGeometry(ReadVertex(mesh, face[0], positions), ReadVertex(mesh, face[1], positions),
            ReadVertex(mesh, face[2], positions));
    }

    private static V3 ReadVertex(Surface mesh, int index, Vector3RecordCodec positions)
    {
        if (mesh.Vertices is PagedList<double[]> vertices)
        {
            Span<V3> point = stackalloc V3[1];
            vertices.ReadRange(index, point, positions);
            return point[0];
        }

        return new V3(mesh.Vertices[index]);
    }

    // Sampling a virtual subdivision constrains simplified face interiors while
    // retaining the area-weighted normals of that same sampled surface.
    // The measured mesh is never modified.
    private static void SampleTriangle(BinaryHashIndex<V3, V3> normals, V3 a, V3 b, V3 c,
        V3 camera, double maximumEdge, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var ab = (b - a).Length;
        var bc = (c - b).Length;
        var ca = (a - c).Length;
        if (Math.Max(ab, Math.Max(bc, ca)) <= maximumEdge)
        {
            AccumulateTriangle(normals, a, b, c, camera);
            return;
        }

        // Bisect the longest edge so thin triangles do not allocate a square
        // sampling grid based on their length. Every leaf covers at most one
        // sampling interval, including the interior of very large faces.
        if (ab >= bc && ab >= ca)
        {
            var middle = (a + b) / 2;
            SampleTriangle(normals, a, middle, c, camera, maximumEdge, cancellation);
            SampleTriangle(normals, middle, b, c, camera, maximumEdge, cancellation);
        }
        else if (bc >= ca)
        {
            var middle = (b + c) / 2;
            SampleTriangle(normals, a, b, middle, camera, maximumEdge, cancellation);
            SampleTriangle(normals, a, middle, c, camera, maximumEdge, cancellation);
        }
        else
        {
            var middle = (c + a) / 2;
            SampleTriangle(normals, a, b, middle, camera, maximumEdge, cancellation);
            SampleTriangle(normals, middle, b, c, camera, maximumEdge, cancellation);
        }
    }

    private static void AccumulateTriangle(BinaryHashIndex<V3, V3> normals, V3 a, V3 b, V3 c, V3 camera)
    {
        var normal = FacingNormal(a, b, c, camera);
        ReadOnlySpan<V3> points = [a, b, c];
        foreach (var point in points)
        {
            normals.AddOrUpdate(point, default(V3) + normal, normal,
                static (accumulated, contribution) => accumulated + contribution, out _);
        }
    }

    private static V3 FacingNormal(V3 a, V3 b, V3 c, V3 camera)
    {
        var normal = (b - a).Cross(c - a);
        return normal.Dot(camera - (a + b + c) / 3) < 0 ? normal * -1 : normal;
    }
}
