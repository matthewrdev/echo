using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Pages;
using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Tiling;

public static class TileGeometryWeld
{
    public static Surface Join(Surface source, CancellationToken cancellation, WorkBuffers? work = null)
    {
        // Photograph assignment splits shared vertices at chart boundaries. Those
        // seams are not geometric boundaries and must not lock LOD simplification.
        var mesh = work?.Surface() ?? new Surface();
        using var scratch = work?.CreateScope(preferResident: true);
        var positions = new BinaryHashIndex<V3, int>(source.Vertices.Count,
            new PositionKeyCodec(), new IntRecordCodec(), scratch, cancellation);
        IList<int> remap = scratch?.Filled(source.Vertices.Count, 0, new IntRecordCodec(), cancellation)
            ?? new int[source.Vertices.Count];
        for (var index = 0; index < source.Vertices.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var vertex = source.Vertices[index];
            var point = new V3(vertex);
            if (!positions.TryGetValue(point, out var mapped))
            {
                mapped = mesh.Vertices.Count;
                positions.Add(point, mapped);
                mesh.Vertices.Add(vertex);
            }

            remap[index] = mapped;
        }

        for (var index = 0; index < source.Faces.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = source.Faces[index];
            mesh.Faces.Add([remap[face[0]], remap[face[1]], remap[face[2]]]);
        }

        // Face order and geometry are unchanged, so per-face photograph choices
        // remain valid. Reduced tiles receive fresh photograph assignments later.
        mesh.SourceImages = source.SourceImages;
        return mesh;
    }
}
