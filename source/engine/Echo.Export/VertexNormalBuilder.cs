using Echo.Geometry;

namespace Echo.Export;

/// <summary>Accumulates area-weighted unit normals that every vertex at one position shares.</summary>
internal sealed class VertexNormalBuilder
{
    private readonly float[] positions;
    private readonly int[] groups;
    private readonly V3[] sums;

    internal VertexNormalBuilder(float[] positions)
    {
        this.positions = positions;
        groups = new int[positions.Length / 3];
        // Texture seams repeat a position with different UVs. One normal per position keeps
        // the surface continuous across them and lets Draco still merge exact duplicates.
        var representatives = new Dictionary<V3, int>();
        for (var vertex = 0; vertex < groups.Length; vertex++)
        {
            var position = Position(vertex);
            if (!representatives.TryGetValue(position, out var group))
            {
                group = representatives.Count;
                representatives.Add(position, group);
            }

            groups[vertex] = group;
        }

        sums = new V3[representatives.Count];
    }

    internal void Add(int first, int second, int third)
    {
        var origin = Position(first);
        var areaNormal = (Position(second) - origin).Cross(Position(third) - origin);
        sums[groups[first]] += areaNormal;
        sums[groups[second]] += areaNormal;
        sums[groups[third]] += areaNormal;
    }

    internal float[] Build()
    {
        var normals = new float[positions.Length];
        for (var vertex = 0; vertex < groups.Length; vertex++)
        {
            var sum = sums[groups[vertex]];
            var length = sum.Length;
            var normal = length > 0 ? sum / length : new V3(0, 1, 0);
            normals[3 * vertex] = (float)normal.X;
            normals[3 * vertex + 1] = (float)normal.Y;
            normals[3 * vertex + 2] = (float)normal.Z;
        }

        return normals;
    }

    private V3 Position(int vertex) => new(positions[3 * vertex], positions[3 * vertex + 1], positions[3 * vertex + 2]);
}
