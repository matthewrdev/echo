using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
using Echo.Models;

namespace Echo.Export;

internal sealed class GlbGeometry
{
    private readonly JsonArray accessors;
    private readonly JsonArray views;
    private readonly byte[] binary;

    internal GlbGeometry(JsonObject root, byte[] binary)
    {
        accessors = root["accessors"]!.AsArray();
        views = root["bufferViews"]!.AsArray();
        this.binary = binary;
    }

    internal ReadOnlySpan<byte> View(int index)
    {
        var view = views[index]!;
        if (view["buffer"]!.GetValue<int>() != 0 || view["extensions"]?["EXT_meshopt_compression"] != null)
        {
            throw new EchoException("Expected an embedded, non-meshopt buffer.", 2);
        }

        return binary.AsSpan(view["byteOffset"]?.GetValue<int>() ?? 0, view["byteLength"]!.GetValue<int>());
    }

    internal void Append(JsonObject primitive, Matrix4x4 transform, Surface mesh, List<double[]> uvs,
        Dictionary<TexturedPoint, int> welded, CancellationToken cancellation, bool solid = false)
    {
        if ((primitive["mode"]?.GetValue<int>() ?? 4) != 4 || primitive["targets"] != null)
        {
            throw new EchoException("Remesh requires static triangles.", 2);
        }

        var attributes = primitive["attributes"]!;
        var position = Accessor(attributes["POSITION"], "VEC3");
        var texture = solid ? null : Accessor(attributes["TEXCOORD_0"], "VEC2");
        var index = primitive["indices"] == null ? null : Accessor(primitive["indices"], "SCALAR");
        var count = position["count"]!.GetValue<int>();
        var elements = index?["count"]!.GetValue<int>() ?? count;
        var validVertices = count is > 0 and <= 20_000_000 && (texture == null || count == texture["count"]!.GetValue<int>());
        var validIndices = elements is > 0 and <= 120_000_000 && elements % 3 == 0;
        if (!validVertices || !validIndices)
        {
            throw new EchoException("Invalid or excessive GLB triangle or vertex counts.", 2);
        }

        var positions = new float[count * 3];
        var coords = new float[count * 2];
        var indices = new uint[elements];
        if (primitive["extensions"]?["KHR_draco_mesh_compression"] is JsonObject draco)
        {
            Decode(draco, positions, solid ? null : coords, indices);
        }
        else
        {
            ReadVectors(position, 3, positions);
            if (texture != null)
            {
                ReadVectors(texture, 2, coords);
            }
            ReadIndices(index, indices);
        }

        var map = new int[count];
        for (var i = 0; i < count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var point = Vector3.Transform(new Vector3(positions.AsSpan(i * 3, 3)), transform);
            var uv = solid ? new Vector2(.5f) : new Vector2(coords.AsSpan(i * 2, 2));
            if (!float.IsFinite(point.LengthSquared()) || !float.IsFinite(uv.LengthSquared()))
            {
                throw new EchoException("Non-finite vertex or texture coordinate.", 2);
            }

            var key = new TexturedPoint(point, uv);
            if (!welded.TryGetValue(key, out var id))
            {
                id = mesh.Vertices.Count;
                welded.Add(key, id);
                mesh.Vertices.Add([point.X, point.Y, point.Z]);
                uvs.Add([uv.X, uv.Y]);
            }

            map[i] = id;
        }

        var reverse = transform.GetDeterminant() < 0;
        for (var i = 0; i < elements; i += 3)
        {
            var a = map[indices[i]];
            var b = map[indices[i + 1]];
            var c = map[indices[i + 2]];
            // Draco can quantize distinct chart corners onto the same position.
            // A zero-length edge cannot survive another Edgebreaker encode.
            var first = new Vector3(positions.AsSpan((int)indices[i] * 3, 3));
            var second = new Vector3(positions.AsSpan((int)indices[i + 1] * 3, 3));
            var third = new Vector3(positions.AsSpan((int)indices[i + 2] * 3, 3));
            var distinct = first != second && second != third && third != first;
            if (distinct)
            {
                mesh.Faces.Add(reverse ? [a, c, b] : [a, b, c]);
            }
        }
    }

    internal void WriteTriangles(JsonObject primitive, Matrix4x4 transform, BinaryWriter writer)
    {
        var mode = primitive["mode"]?.GetValue<int>() ?? 4;
        if (mode is not (4 or 5 or 6) || primitive["targets"] != null)
        {
            throw new EchoException("Expected static triangle geometry.", 2);
        }

        var position = Accessor(primitive["attributes"]!["POSITION"], "VEC3");
        var index = primitive["indices"] == null ? null : Accessor(primitive["indices"], "SCALAR");
        var count = position["count"]!.GetValue<int>();
        var elements = index?["count"]!.GetValue<int>() ?? count;
        var invalidCount = count is <= 0 or > 20_000_000 || elements is < 3 or > 120_000_000;
        if (invalidCount || (mode == 4 && elements % 3 != 0))
        {
            throw new EchoException("Invalid triangle accessor counts.", 2);
        }

        var positions = new float[count * 3];
        var indices = new uint[elements];
        if (primitive["extensions"]?["KHR_draco_mesh_compression"] is JsonObject draco)
        {
            if (mode != 4)
            {
                throw new EchoException("Expected a Draco triangle list.", 2);
            }

            Decode(draco, positions, null, indices);
        }
        else
        {
            ReadVectors(position, 3, positions);
            ReadIndices(index, indices);
        }

        var points = System.Runtime.InteropServices.MemoryMarshal.Cast<float, Vector3>(positions.AsSpan());
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = Vector3.Transform(points[i], transform);
            if (!float.IsFinite(points[i].LengthSquared()))
            {
                throw new EchoException("Invalid transformed position.", 2);
            }
        }

        for (var i = 2; i < elements; i += mode == 4 ? 3 : 1)
        {
            var first = mode == 6 ? 0 : i - 2;
            var flip = mode == 5 && i % 2 != 0;
            WritePoint(writer, points[checked((int)indices[flip ? i - 1 : first])]);
            WritePoint(writer, points[checked((int)indices[flip ? first : i - 1])]);
            WritePoint(writer, points[checked((int)indices[i])]);
        }
    }

    private void WritePoint(BinaryWriter writer, Vector3 point)
    {
        writer.Write(point.X);
        writer.Write(point.Y);
        writer.Write(point.Z);
    }

    private JsonObject Accessor(JsonNode? reference, string type)
    {
        var index = reference?.GetValue<int>() ?? throw new EchoException("Expected POSITION and TEXCOORD_0 attributes.", 2);
        var accessor = accessors[index]!.AsObject();
        if (accessor["type"]!.GetValue<string>() != type || accessor["sparse"] != null)
        {
            throw new EchoException("Unexpected or sparse GLB accessor.", 2);
        }

        return accessor;
    }

    private void ReadVectors(JsonObject accessor, int dimensions, float[] values)
    {
        var view = accessor["bufferView"]!.GetValue<int>();
        var data = View(view)[(accessor["byteOffset"]?.GetValue<int>() ?? 0)..];
        var type = accessor["componentType"]!.GetValue<int>();
        var normalized = dimensions == 2 && accessor["normalized"]?.GetValue<bool>() == true;
        var width = type switch
        {
            5126 => 4,
            5123 when normalized => 2,
            5121 when normalized => 1,
            _ => throw new EchoException("Expected float positions and float or normalized UVs.", 2)
        };
        var stride = views[view]!["byteStride"]?.GetValue<int>() ?? dimensions * width;
        if (stride < dimensions * width)
        {
            throw new EchoException("Invalid GLB vertex stride.", 2);
        }

        for (var i = 0; i < values.Length; i++)
        {
            var offset = checked(i / dimensions * stride + i % dimensions * width);
            values[i] = width switch
            {
                4 => BinaryPrimitives.ReadSingleLittleEndian(data[offset..]),
                2 => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]) / 65535f,
                _ => data[offset] / 255f
            };
        }
    }

    private void ReadIndices(JsonObject? index, uint[] indices)
    {
        if (index == null)
        {
            for (var i = 0; i < indices.Length; i++)
            {
                indices[i] = (uint)i;
            }

            return;
        }

        var data = View(index["bufferView"]!.GetValue<int>())[(index["byteOffset"]?.GetValue<int>() ?? 0)..];
        var type = index["componentType"]!.GetValue<int>();
        for (var i = 0; i < indices.Length; i++)
        {
            indices[i] = type switch
            {
                5121 => data[i],
                5123 => BinaryPrimitives.ReadUInt16LittleEndian(data[(i * 2)..]),
                5125 => BinaryPrimitives.ReadUInt32LittleEndian(data[(i * 4)..]),
                _ => throw new EchoException("Expected unsigned triangle indices.", 2)
            };
        }
    }

    private unsafe void Decode(JsonObject draco, float[] positions, float[]? coords, uint[] indices)
    {
        var bytes = View(draco["bufferView"]!.GetValue<int>());
        var attributes = draco["attributes"]!;
        var position = attributes["POSITION"]!.GetValue<int>();
        var texture = coords == null ? -1 : attributes["TEXCOORD_0"]!.GetValue<int>();
        fixed (byte* source = bytes)
        fixed (float* xyz = positions, uv = coords)
        fixed (uint* triangles = indices)
        {
            if (DracoNative.Surface(source, bytes.Length, position, texture, positions.Length / 3,
                indices.Length / 3, xyz, uv, triangles) != 0)
            {
                throw new EchoException("Draco geometry could not be decoded or disagrees with the GLB accessors.", 2);
            }
        }
    }
}
