using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Meshing.Visibility;
using Echo.Models;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using MathNet.Numerics.LinearAlgebra;
using MathNet.Numerics.LinearAlgebra.Double;

namespace Echo.Meshing.Boundary;

public static class SurfaceBoundaryTrimmer
{
    public static Surface Trim(Surface surface, MeshDepthContext depth, Settings settings, double voxel,
        CancellationToken cancellation, WorkBuffers? work = null)
    {
        cancellation.ThrowIfCancellationRequested();
        var disabled = settings.MeshBoundaryTrim == BoundaryTrimMode.Off || settings.ProcessingKind == ProcessingKind.Lod;
        var insufficient = depth.Views.Length < 3 || surface.Faces.Count < 100;
        if (disabled || insufficient)
        {
            return surface;
        }

        using var scratch = work?.CreateScope(preferResident: true);
        using var snapshot = new SurfaceGeometrySnapshot(surface, cancellation);
        var reader = snapshot.Reader;
        var subject = settings.MeshBoundaryTrim.UsesSubjectField();
        var field = subject ? SubjectObservations.Estimate(depth, cancellation, settings.MeshBoundaryTrim == BoundaryTrimMode.Guide) : null;
        if (subject && field == null)
        {
            return surface;
        }

        var topology = SurfaceTopologyBuilder.Build(surface, cancellation, scratch);
        IList<byte> flags;
        if (field != null)
        {
            flags = scratch?.Filled(surface.Faces.Count, (byte)0, new ByteRecordCodec(), cancellation) ?? new byte[surface.Faces.Count];
            for (var i = 0; i < flags.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                var triangle = reader.Triangle(reader.Face(i));
                if (!field.Contains((triangle.A + triangle.B + triangle.C) / 3))
                {
                    flags[i] = BoundaryFaceFlags.Remove;
                }
            }
        }
        else
        {
            var frame = FitProjection(reader, surface.Vertices.Count, cancellation);
            if (!(frame.Span > 0))
            {
                return surface;
            }

            flags = BoundaryEvidence.Classify(reader, surface.Faces.Count, frame, topology, depth.Views,
                settings.CloudDepthTolerance, voxel, settings.MeshBoundaryTrim, cancellation, scratch);
        }

        var removed = BoundaryPeel.Apply(reader, surface.Vertices.Count, topology, flags, cancellation, scratch, subject);
        var limit = settings.MeshBoundaryTrim switch
        {
            BoundaryTrimMode.Subject or BoundaryTrimMode.Guide => .85,
            BoundaryTrimMode.Aggressive => .35,
            _ => .20
        };
        if (removed == 0 || removed > surface.Faces.Count * limit)
        {
            return surface;
        }

        return CopyRetained(surface, reader, flags, BoundaryFaceFlags.Removed, cancellation, scratch, work);
    }

    internal static Surface CopyRetained(Surface surface, SurfaceGeometryReader reader, IList<byte> flags,
        byte excluded, CancellationToken cancellation, WorkBuffers? scratch, WorkBuffers? work)
    {
        IList<int> map = scratch?.Filled(surface.Vertices.Count, -1, new IntRecordCodec(), cancellation)
            ?? Enumerable.Repeat(-1, surface.Vertices.Count).ToArray();
        var output = work?.Surface() ?? new Surface();
        var writer = new BufferedSurfaceGeometryWriter(output);
        Span<int> vertices = stackalloc int[3];
        for (var i = 0; i < flags.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            if ((flags[i] & excluded) != 0)
            {
                continue;
            }

            var face = reader.Face(i);
            for (var j = 0; j < 3; j++)
            {
                var vertex = face[j];
                if (map[vertex] < 0)
                {
                    map[vertex] = writer.AddVertex(reader.Vertex(vertex));
                }

                vertices[j] = map[vertex];
            }

            writer.AddFace(new SurfaceTriangleVertices(vertices[0], vertices[1], vertices[2]));
            if (surface.SourceImages.Count > 0)
            {
                output.SourceImages.Add(surface.SourceImages[i]);
            }
        }

        writer.Flush();
        return output;
    }

    private static BoundaryProjection FitProjection(SurfaceGeometryReader reader, int vertices, CancellationToken cancellation)
    {
        var mean = new V3();
        var matrix = DenseMatrix.Create(3, 3, 0);
        for (var index = 0; index < vertices; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var position = reader.Vertex(index);
            var d = position - mean;
            mean += d / (index + 1);
            var e = position - mean;
            matrix[0, 0] += d.X * e.X;
            matrix[0, 1] += d.X * e.Y;
            matrix[0, 2] += d.X * e.Z;
            matrix[1, 1] += d.Y * e.Y;
            matrix[1, 2] += d.Y * e.Z;
            matrix[2, 2] += d.Z * e.Z;
        }

        matrix[1, 0] = matrix[0, 1];
        matrix[2, 0] = matrix[0, 2];
        matrix[2, 1] = matrix[1, 2];
        var fit = matrix.Evd(Symmetricity.Symmetric);
        var axes = Enumerable.Range(0, 3).OrderByDescending(i => fit.EigenValues[i].Real).ToArray();
        var right = new V3(fit.EigenVectors.Column(axes[0]).ToArray());
        var up = new V3(fit.EigenVectors.Column(axes[1]).ToArray());
        var radius = 0d;
        for (var index = 0; index < vertices; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            radius = Math.Max(radius, (reader.Vertex(index) - mean).Length);
        }

        return new BoundaryProjection(mean, right, up, radius * 2.05);
    }
}
