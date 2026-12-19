using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Echo.Models;

namespace Echo.Export;

public sealed class TexturedGlbReader : ITexturedGlbReader
{
    public TexturedGlb Read(string path, CancellationToken cancellation)
    {
        try
        {
            var root = ReadDocument(path, out var binary);
            var transform = WorldTransform(root);
            var primitives = root["meshes"]![0]!["primitives"]!.AsArray();
            var geometry = new GlbGeometry(root, binary);
            var mesh = new Surface();
            var uvs = new List<double[]>();
            var welded = new Dictionary<TexturedPoint, int>();
            int? image = null;
            foreach (var item in primitives)
            {
                var primitive = item!.AsObject();
                var atlas = AtlasIndex(root, primitive);
                if (image.HasValue && image != atlas)
                {
                    throw new EchoException("Remesh requires a single base colour atlas.", 2);
                }

                image = atlas;
                geometry.Append(primitive, transform, mesh, uvs, welded, cancellation);
            }

            if (mesh.Faces.Count == 0 || image == null)
            {
                throw new EchoException("No textured triangles found.", 2);
            }

            var view = root["images"]![image.Value]!["bufferView"]!.GetValue<int>();
            return new TexturedGlb(mesh, uvs, geometry.View(view).ToArray());
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException
            or IndexOutOfRangeException or OverflowException or NullReferenceException or EndOfStreamException)
        {
            throw new EchoException("Malformed or unsupported textured GLB. Check the scene, mesh accessors and embedded image.", 2);
        }
    }

    public TexturedGlb Combine(string path, int atlasSize, double? weldDistance)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var source = extension switch
        {
            ".glb" => CombineScene(path, atlasSize),
            ".obj" => MeshFileImport.Obj(path, atlasSize),
            ".ply" => MeshFileImport.Ply(path, atlasSize),
            _ => throw new EchoException("Use a GLB, OBJ or PLY mesh.", 2)
        };
        return weldDistance.HasValue ? SurfaceWeld.Apply(source, weldDistance.Value) : source;
    }

    private TexturedGlb CombineScene(string path, int atlasSize)
    {
        var root = ReadDocument(path, out var binary);
        if (root["animations"] != null || root["skins"] != null)
        {
            throw new EchoException("Expected a static GLB.", 2);
        }

        var geometry = new GlbGeometry(root, binary);
        var parts = new Dictionary<int, AtlasPart>();
        var maps = new Dictionary<int, Dictionary<TexturedPoint, int>>();
        foreach (var instance in Instances(root, false))
        {
            foreach (var item in root["meshes"]![instance.Mesh]!["primitives"]!.AsArray())
            {
                var primitive = item!.AsObject();
                var material = primitive["material"]?.GetValue<int>() ?? -1;
                var pbr = material < 0 ? null : root["materials"]![material]!["pbrMetallicRoughness"];
                var image = pbr?["baseColorTexture"] == null ? -1 : AtlasIndex(root, primitive);
                var key = image < 0 ? -2 - material : image;
                if (!parts.TryGetValue(key, out var part))
                {
                    var bytes = image < 0
                        ? MeshFileImport.Colour(pbr?["baseColorFactor"]?.AsArray().Select(v => v!.GetValue<double>()).ToArray())
                        : geometry.View(root["images"]![image]!["bufferView"]!.GetValue<int>()).ToArray();
                    part = new AtlasPart { Image = bytes };
                    parts.Add(key, part);
                    maps.Add(key, []);
                }

                geometry.Append(primitive, instance.Transform, part.Mesh, part.Uvs, maps[key], default, image < 0);
            }
        }

        return AtlasPacking.Combine(parts.Values.ToList(), atlasSize);
    }

    private JsonObject ReadDocument(string path, out byte[] binary)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        var valid = reader.ReadUInt32() == 0x46546c67 && reader.ReadUInt32() == 2
            && reader.ReadUInt32() == reader.BaseStream.Length;
        if (!valid)
        {
            throw new EchoException("Expected a GLB 2.0 file.", 2);
        }

        var root = JsonNode.Parse(Chunk(reader, 0x4e4f534a))!.AsObject();
        binary = Chunk(reader, 0x004e4942);
        return root;
    }

    public void WriteTriangles(string path, Stream destination, bool ignoreRotations)
    {
        var root = ReadDocument(path, out var binary);
        var geometry = new GlbGeometry(root, binary);
        using var writer = new BinaryWriter(destination, System.Text.Encoding.UTF8, leaveOpen: true);
        foreach (var instance in Instances(root, ignoreRotations))
        {
            foreach (var item in root["meshes"]![instance.Mesh]!["primitives"]!.AsArray())
            {
                geometry.WriteTriangles(item!.AsObject(), instance.Transform, writer);
            }
        }
    }

    private byte[] Chunk(BinaryReader reader, uint expected)
    {
        var size = reader.ReadInt32();
        var valid = reader.ReadUInt32() == expected && size > 0 && size <= reader.BaseStream.Length - reader.BaseStream.Position;
        if (!valid)
        {
            throw new EchoException("Invalid GLB chunk.", 2);
        }

        return reader.ReadBytes(size);
    }

    private int AtlasIndex(JsonObject root, JsonObject primitive)
    {
        var material = primitive["material"]?.GetValue<int>() ?? throw new EchoException("Missing material.", 2);
        var pbr = root["materials"]![material]!["pbrMetallicRoughness"];
        var texture = pbr?["baseColorTexture"] ?? throw new EchoException("Expected a base colour texture.", 2);
        var unsupported = (texture["texCoord"]?.GetValue<int>() ?? 0) != 0
            || texture["extensions"]?["KHR_texture_transform"] != null;
        if (unsupported)
        {
            throw new EchoException("Expected an untransformed TEXCOORD_0 atlas.", 2);
        }

        return root["textures"]![texture["index"]!.GetValue<int>()]!["source"]!.GetValue<int>();
    }

    private Matrix4x4 WorldTransform(JsonObject root)
    {
        var staticScene = root["skins"] == null && root["animations"] == null && root["meshes"]!.AsArray().Count == 1;
        var embedded = root["buffers"]!.AsArray().Count == 1 && root["buffers"]![0]!["uri"] == null;
        if (!staticScene || !embedded)
        {
            throw new EchoException("Expected one static mesh with embedded GLB data.", 2);
        }

        var instances = Instances(root, false).Take(2).ToArray();
        if (instances.Length != 1 || instances[0].Mesh != 0)
        {
            throw new EchoException("Expected a single mesh instance.", 2);
        }

        return instances[0].Transform;
    }

    private IEnumerable<GlbInstance> Instances(JsonObject root, bool ignoreRotations)
    {
        var scene = root["scenes"]![root["scene"]?.GetValue<int>() ?? 0]!;
        var nodes = root["nodes"]!.AsArray();
        var pending = new Stack<int>();
        var transforms = new Dictionary<int, Matrix4x4>();
        foreach (var index in scene["nodes"]!.AsArray().Reverse())
        {
            pending.Push(index!.GetValue<int>());
            transforms.Add(pending.Peek(), Matrix4x4.Identity);
        }

        while (pending.TryPop(out var id))
        {
            var node = nodes[id]!.AsObject();
            if (node["skin"] != null)
            {
                throw new EchoException("Skinned GLB nodes are unsupported.", 2);
            }

            if (ignoreRotations)
            {
                var invalidScale = node["scale"] is JsonArray scale && scale.Any(v => v!.GetValue<float>() <= 0);
                if (invalidScale || node["matrix"] != null)
                {
                    throw new EchoException("Expected positive scale and separate node transforms.", 2);
                }

                node.Remove("rotation");
            }

            var transform = LocalTransform(node) * transforms[id];
            if (node["mesh"] != null)
            {
                yield return new GlbInstance(node["mesh"]!.GetValue<int>(), transform);
            }

            if (node["children"] is JsonArray children)
            {
                foreach (var child in children.Reverse())
                {
                    pending.Push(child!.GetValue<int>());
                    transforms.Add(pending.Peek(), transform);
                }
            }
        }
    }

    private Matrix4x4 LocalTransform(JsonObject node)
    {
        if (node["matrix"] is JsonArray matrix)
        {
            var m = matrix.Select(value => value!.GetValue<float>()).ToArray();
            return new Matrix4x4(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7],
                m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
        }

        var scale = node["scale"] is JsonArray s ? new Vector3((float)s[0]!, (float)s[1]!, (float)s[2]!) : Vector3.One;
        var rotation = node["rotation"] is JsonArray r
            ? new Quaternion((float)r[0]!, (float)r[1]!, (float)r[2]!, (float)r[3]!) : Quaternion.Identity;
        var translation = node["translation"] is JsonArray t ? new Vector3((float)t[0]!, (float)t[1]!, (float)t[2]!) : Vector3.Zero;
        return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);
    }
}
