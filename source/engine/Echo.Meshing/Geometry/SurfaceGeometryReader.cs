using System.Buffers;
using System.Runtime.InteropServices;
using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Pages;
using Echo.Storage;

namespace Echo.Meshing.Geometry;

// Decode compact geometry before entering parallel loops. Paged reads use
// value records so neither faces nor positions allocate small arrays.
public sealed class SurfaceGeometryReader
{
    private readonly Surface surface;
    private readonly SurfaceGeometrySnapshot? snapshot;
    private readonly V3RecordCodec vertices = new();
    private readonly SurfaceTriangleVerticesCodec faces = new();

    public SurfaceGeometryReader(Surface surface)
    {
        this.surface = surface;
    }

    internal SurfaceGeometryReader(Surface surface, SurfaceGeometrySnapshot snapshot) : this(surface)
    {
        this.snapshot = snapshot;
    }

    public V3 Vertex(int index)
    {
        if (snapshot is { IsAvailable: true })
        {
            return snapshot.Vertices[index];
        }

        if (surface.Vertices is PagedList<double[]>)
        {
            Span<V3> point = stackalloc V3[1];
            ReadVertices(index, point);
            return point[0];
        }

        return new V3(surface.Vertices[index]);
    }

    public void ReadVertices(int start, Span<V3> destination)
    {
        if (snapshot is { IsAvailable: true })
        {
            snapshot.Vertices.Slice(start, destination.Length).CopyTo(destination);
            return;
        }

        if (surface.Vertices is PagedList<double[]> paged)
        {
            ReadBlock(paged, start, destination, vertices);
            return;
        }

        for (var index = 0; index < destination.Length; index++)
        {
            destination[index] = new V3(surface.Vertices[start + index]);
        }
    }

    public void ReadFaces(int start, Span<SurfaceTriangleVertices> destination)
    {
        if (snapshot is { IsAvailable: true })
        {
            snapshot.Faces.Slice(start, destination.Length).CopyTo(destination);
            return;
        }

        if (surface.Faces is PagedList<int[]> paged)
        {
            ReadBlock(paged, start, destination, faces);
            return;
        }

        for (var index = 0; index < destination.Length; index++)
        {
            var face = surface.Faces[start + index];
            destination[index] = new SurfaceTriangleVertices(face[0], face[1], face[2]);
        }
    }

    // V3 and SurfaceTriangleVertices have sequential fields in record order.
    // Direct reads include dirty pages and skip both the staging array and decoding.
    private void ReadBlock<T, TRecord>(PagedList<T> paged, int start, Span<TRecord> destination,
        Echo.Storage.Records.RecordCodec<TRecord> codec) where TRecord : unmanaged
    {
        var fits = (long)destination.Length * codec.Size <= int.MaxValue;
        var compatible = BitConverter.IsLittleEndian && paged.Codec.Size == codec.Size;
        if (compatible && fits)
        {
            var bytes = MemoryMarshal.AsBytes(destination);
            if (bytes.Length == destination.Length * codec.Size)
            {
                paged.ReadEncodedRecords(start, bytes);
                return;
            }
        }

        paged.ReadRange(start, destination, codec);
    }

    public SurfaceTriangleVertices Face(int index)
    {
        if (snapshot is { IsAvailable: true })
        {
            return snapshot.Faces[index];
        }

        Span<SurfaceTriangleVertices> face = stackalloc SurfaceTriangleVertices[1];
        ReadFaces(index, face);
        return face[0];
    }

    public IEnumerable<SurfaceTriangleVertices> EnumerateFaces(CancellationToken cancellation)
    {
        var buffer = ArrayPool<SurfaceTriangleVertices>.Shared.Rent(4096);
        try
        {
            for (var start = 0; start < surface.Faces.Count;)
            {
                cancellation.ThrowIfCancellationRequested();
                var length = Math.Min(buffer.Length, surface.Faces.Count - start);
                ReadFaces(start, buffer.AsSpan(0, length));
                for (var index = 0; index < length; index++)
                {
                    yield return buffer[index];
                }

                start += length;
            }
        }
        finally
        {
            ArrayPool<SurfaceTriangleVertices>.Shared.Return(buffer);
        }
    }

    internal SurfaceTriangle Triangle(SurfaceTriangleVertices face) => new(Vertex(face.A), Vertex(face.B), Vertex(face.C));
}
