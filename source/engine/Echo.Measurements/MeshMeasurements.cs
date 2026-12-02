using System.Runtime.InteropServices;
using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;

namespace Echo.Measurements;

public static class MeshMeasurements
{
    public static MeshMeasurementResult Measure(Surface mesh, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var reader = new SurfaceGeometryReader(mesh);
        var vertices = new V3[mesh.Vertices.Count];
        reader.ReadVertices(0, vertices);
        var remap = Weld(vertices, cancellation);
        var parents = Enumerable.Range(0, mesh.Faces.Count).ToArray();
        var sizes = Enumerable.Repeat(1, mesh.Faces.Count).ToArray();
        var edges = new Dictionary<MeasurementEdge, MeasurementEdgeIncidence>();
        var areas = new CompensatedSum();
        var degenerate = 0;
        for (var index = 0; index < mesh.Faces.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = reader.Face(index);
            ValidateIndex(face.A, vertices.Length);
            ValidateIndex(face.B, vertices.Length);
            ValidateIndex(face.C, vertices.Length);
            var a = vertices[face.A];
            var b = vertices[face.B];
            var c = vertices[face.C];
            var area = (b - a).Cross(c - a).Length / 2;
            if (!(area > 0) || !double.IsFinite(area))
            {
                degenerate++;
            }
            else
            {
                areas.Add(area);
            }

            AddEdge(remap[face.A], remap[face.B], index, edges, parents, sizes);
            AddEdge(remap[face.B], remap[face.C], index, edges, parents, sizes);
            AddEdge(remap[face.C], remap[face.A], index, edges, parents, sizes);
        }

        var shells = new Dictionary<int, MeasurementShell>();
        for (var index = 0; index < mesh.Faces.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = reader.Face(index);
            ref var shell = ref CollectionsMarshal.GetValueRefOrAddDefault(shells, Root(parents, index), out var exists);
            if (!exists)
            {
                shell.Origin = vertices[face.A];
            }

            // Each shell has its own local origin so distant components do not
            // lose their small edge differences in world-coordinate products.
            var a = vertices[face.A] - shell.Origin;
            var b = vertices[face.B] - shell.Origin;
            var c = vertices[face.C] - shell.Origin;
            shell.Add(a.Dot(b.Cross(c)) / 6);
        }

        var report = new MeshMeasurementResult
        {
            Faces = mesh.Faces.Count,
            Components = shells.Count,
            SurfaceArea = areas.Value,
            DegenerateFaces = degenerate,
            BoundaryEdges = edges.Values.Count(edge => edge.Count == 1),
            NonManifoldEdges = edges.Values.Count(edge => edge.Count > 2),
            WindingConflicts = edges.Values.Count(edge => edge.Count == 2 && edge.Orientation != 0)
        };
        var volume = new CompensatedSum();
        foreach (var shell in shells.Values)
        {
            volume.Add(Math.Abs(shell.Volume));
        }

        return report with
        {
            EnclosedVolume = report.Closed && double.IsFinite(volume.Value) ? volume.Value : null
        };
    }

    private static int[] Weld(V3[] vertices, CancellationToken cancellation)
    {
        var positions = new Dictionary<V3, int>();
        var remap = new int[vertices.Length];
        for (var index = 0; index < vertices.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var point = vertices[index];
            var finite = double.IsFinite(point.X) && double.IsFinite(point.Y) && double.IsFinite(point.Z);
            if (!finite)
            {
                throw new ArgumentException("Mesh positions must be finite.", nameof(vertices));
            }

            ref var mapped = ref CollectionsMarshal.GetValueRefOrAddDefault(positions, point, out var exists);
            if (!exists)
            {
                mapped = index;
            }

            remap[index] = mapped;
        }

        return remap;
    }

    private static void ValidateIndex(int index, int count)
    {
        if ((uint)index >= (uint)count)
        {
            throw new ArgumentException("A mesh face references a missing vertex.");
        }
    }

    private static void AddEdge(int a, int b, int face, Dictionary<MeasurementEdge, MeasurementEdgeIncidence> edges, int[] parents, int[] sizes)
    {
        var key = new MeasurementEdge(Math.Min(a, b), Math.Max(a, b));
        ref var edge = ref CollectionsMarshal.GetValueRefOrAddDefault(edges, key, out var exists);
        if (exists)
        {
            var first = Root(parents, edge.FirstFace);
            var second = Root(parents, face);
            if (first != second)
            {
                if (sizes[first] < sizes[second])
                {
                    (first, second) = (second, first);
                }

                parents[second] = first;
                sizes[first] += sizes[second];
            }
        }
        else
        {
            edge.FirstFace = face;
        }

        edge.Count++;
        edge.Orientation += a < b ? 1 : -1;
    }

    private static int Root(int[] parents, int index)
    {
        while (parents[index] != index)
        {
            parents[index] = parents[parents[index]];
            index = parents[index];
        }

        return index;
    }
}
