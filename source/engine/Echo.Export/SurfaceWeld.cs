using System.Numerics;
using Echo.Models;

namespace Echo.Export;

internal static class SurfaceWeld
{
    public static TexturedGlb Apply(TexturedGlb source, double distance)
    {
        if (!(distance > 0 && double.IsFinite(distance)))
        {
            throw new EchoException("Expected a positive weld distance.", 2);
        }

        var mesh = new Surface();
        var uvs = new List<double[]>();
        var cells = new Dictionary<Vector3, List<Vector3>>();
        var indices = new Dictionary<TexturedPoint, int>();
        var map = new int[source.Mesh.Vertices.Count];
        for (var i = 0; i < map.Length; i++)
        {
            var v = source.Mesh.Vertices[i];
            var point = new Vector3((float)v[0], (float)v[1], (float)v[2]);
            var scaled = point / (float)distance;
            var cell = new Vector3(MathF.Floor(scaled.X), MathF.Floor(scaled.Y), MathF.Floor(scaled.Z));
            var nearest = Find(cells, cell, point, distance);
            if (nearest == null)
            {
                if (!cells.TryGetValue(cell, out var entry))
                {
                    entry = [];
                    cells.Add(cell, entry);
                }

                entry.Add(point);
            }

            var position = nearest ?? point;
            var uv = source.Uvs[i];
            var key = new TexturedPoint(position, new Vector2((float)uv[0], (float)uv[1]));
            if (!indices.TryGetValue(key, out var index))
            {
                index = mesh.Vertices.Count;
                indices.Add(key, index);
                mesh.Vertices.Add([position.X, position.Y, position.Z]);
                uvs.Add(uv);
            }

            map[i] = index;
        }

        foreach (var face in source.Mesh.Faces)
        {
            var a = map[face[0]];
            var b = map[face[1]];
            var c = map[face[2]];
            var ab = new Echo.Geometry.V3(mesh.Vertices[b]) - new Echo.Geometry.V3(mesh.Vertices[a]);
            var ac = new Echo.Geometry.V3(mesh.Vertices[c]) - new Echo.Geometry.V3(mesh.Vertices[a]);
            if (ab.Cross(ac).Length > 0)
            {
                mesh.Faces.Add([a, b, c]);
            }
        }

        return new TexturedGlb(mesh, uvs, source.Atlas);
    }

    private static Vector3? Find(Dictionary<Vector3, List<Vector3>> cells, Vector3 cell, Vector3 point, double distance)
    {
        Vector3? result = null;
        var best = distance * distance;
        for (var i = 0; i < 27; i++)
        {
            var offset = new Vector3(i % 3 - 1, i / 3 % 3 - 1, i / 9 - 1);
            if (!cells.TryGetValue(cell + offset, out var candidates))
            {
                continue;
            }

            foreach (var candidate in candidates)
            {
                var squared = Vector3.DistanceSquared(candidate, point);
                if (squared <= best)
                {
                    result = candidate;
                    best = squared;
                }
            }
        }

        return result;
    }
}
