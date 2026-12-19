using Echo.Geometry;
using Echo.Models;
using Echo.Storage;
using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Simplification;

internal readonly record struct CollapseOutput
{
    public IList<int>? Vertices
    {
        get; init;
    }
    public IList<Vertex>? States
    {
        get; init;
    }
    public IList<double>? Tolerances
    {
        get; init;
    }
    public IList<bool>? UnchangedFaces
    {
        get; init;
    }

    public bool RequiresCompaction => Vertices != null || UnchangedFaces != null;

    public Surface Compact(Surface sourceMesh, CollapseTopology topology, WorkBuffers? work, WorkBuffers? outputWork,
        PooledBuffer<int>? textureVertices, IList<double>? tolerances, IReadOnlyList<bool>? inputUnchangedFaces,
        SimplificationProgress updates, CancellationToken cancellation)
    {
        updates.Start(SimplificationPhase.Output, topology.Faces.Count, "triangles");
        var validatingRecovery = inputUnchangedFaces != null && UnchangedFaces != null;
        var result = validatingRecovery
            ? SimplificationGeometry.ValidationSurface(outputWork, out _, out _)
            : outputWork?.Surface() ?? new Surface();
        using var remapBuffer = work == null ? new PooledBuffer<int>(topology.Vertices.Count, -1) : null;
        IList<int> remap = work?.Filled(topology.Vertices.Count, -1, new IntRecordCodec(), cancellation) ?? remapBuffer!;
        var positionCodec = new PositionRecordCodec();
        var faceCodec = new FaceVerticesCodec();
        Span<int> output = stackalloc int[3];
        var originalTriangles = UnchangedFaces == null ? null : new SurfaceCollapseTriangleSource(sourceMesh);
        for (var i = 0; i < topology.Faces.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            updates.Advance(i);
            if (!topology.Removed[i])
            {
                var face = topology.Faces[i];
                if (UnchangedFaces != null)
                {
                    var currentTriangle = new TriangleGeometry(topology.Vertices[face.A].Position,
                        topology.Vertices[face.B].Position, topology.Vertices[face.C].Position);
                    UnchangedFaces.Add(inputUnchangedFaces?[i] != false && currentTriangle == originalTriangles!.Read(i));
                }

                for (var j = 0; j < 3; j++)
                {
                    var v = face[j];
                    var index = remap[v];
                    if (index < 0)
                    {
                        index = result.Vertices.Count;
                        remap[v] = index;
                        SimplificationGeometry.AddVertex(result, topology.Vertices[v].Position, positionCodec);
                        Vertices?.Add(textureVertices == null ? v : textureVertices[v]);
                        States?.Add(topology.Vertices[v]);
                        if (Tolerances != null)
                        {
                            Tolerances.Add(tolerances![v]);
                        }
                    }

                    output[j] = index;
                }

                SimplificationGeometry.AddFace(result, new FaceVertices(output[0], output[1], output[2]), faceCodec);
            }
        }

        updates.Complete(result.Faces.Count);
        return result;
    }
}
