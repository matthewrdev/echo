using Echo.Geometry;

namespace Echo.Export;

// Compare two decodes because Edgebreaker reorders vertices relative to the input.
internal static class DracoPositionCheck
{
    internal static bool Accept(DracoMeshInfo original, DracoMeshInfo candidate, int bits, bool exactPositions)
    {
        var sameCounts = original.vertices == candidate.vertices && original.triangles == candidate.triangles;
        if (!sameCounts || candidate.length >= original.length)
        {
            return false;
        }

        var positions = new float[checked(original.vertices * 3)];
        var reduced = new float[positions.Length];
        var uvs = new float[checked(original.vertices * 2)];
        var otherUvs = new float[uvs.Length];
        var faces = new uint[checked(original.triangles * 3)];
        var otherFaces = new uint[faces.Length];
        var decoded = Decode(original, positions, uvs, faces) && Decode(candidate, reduced, otherUvs, otherFaces);
        var sameMapping = faces.AsSpan().SequenceEqual(otherFaces) && uvs.AsSpan().SequenceEqual(otherUvs);
        if (!decoded || !sameMapping)
        {
            return false;
        }

        if (exactPositions)
        {
            return positions.AsSpan().SequenceEqual(reduced);
        }

        var extent = Math.Max(original.maxX - original.minX,
            Math.Max(original.maxY - original.minY, original.maxZ - original.minZ));
        var limit = (double)extent / ((1 << bits) - 1);
        for (var i = 0; i < positions.Length; i += 3)
        {
            var delta = Point(positions, i) - Point(reduced, i);
            if (!(delta.Dot(delta) <= limit * limit))
            {
                return false;
            }
        }

        for (var i = 0; i < faces.Length; i += 3)
        {
            var a = checked((int)faces[i] * 3);
            var b = checked((int)faces[i + 1] * 3);
            var c = checked((int)faces[i + 2] * 3);
            var before = Normal(positions, a, b, c);
            var after = Normal(reduced, a, b, c);
            if (!(before.Dot(after) > 0))
            {
                return false;
            }
        }

        return true;
    }

    private static V3 Point(float[] values, int i) => new(values[i], values[i + 1], values[i + 2]);

    private static V3 Normal(float[] values, int a, int b, int c)
    {
        var origin = Point(values, a);
        return (Point(values, b) - origin).Cross(Point(values, c) - origin);
    }

    private static unsafe bool Decode(DracoMeshInfo info, float[] positions, float[] uvs, uint[] faces)
    {
        fixed (float* p = positions, u = uvs)
        fixed (uint* f = faces)
        {
            return DracoNative.Surface((byte*)info.data, info.length, info.positionId, info.uvId,
                info.vertices, info.triangles, p, u, f) == 0;
        }
    }
}
