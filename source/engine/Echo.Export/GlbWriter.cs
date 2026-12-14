using System.Text;
using System.Text.Json;
using Echo.Models;
using Echo.Infrastructure;

namespace Echo.Export;

public sealed class GlbWriter : IGlbWriter
{
    private readonly IAtomicFileWriter fileOperations;

    public GlbWriter(IAtomicFileWriter fileOperations)
    {
        this.fileOperations = fileOperations;
    }

    public void Write(string output, Surface mesh, IList<double[]> uvs, byte[] texture)
    {
        using var input = new MemoryStream(texture, writable: false);
        Write(output, mesh, uvs, input);
    }

    /// <summary>Writes mesh positions, normals, UVs and the encoded texture stream as an atomic GLB artifact.</summary>
    public void Write(string output, Surface mesh, IList<double[]> uvs, Stream texture)
    {
        if (mesh.Vertices.Count == 0 || mesh.Faces.Count == 0 || uvs.Count != mesh.Vertices.Count)
        {
            throw new EchoException("Invalid mesh/UV data.");
        }

        if (!texture.CanSeek)
        {
            throw new ArgumentException("GLB textures require a sized stream.", nameof(texture));
        }

        var textureLength = checked((int)(texture.Length - texture.Position));
        var positions = new float[checked(mesh.Vertices.Count * 3)];
        var filled = 0;
        foreach (var vertex in mesh.Vertices)
        {
            for (var axis = 0; axis < 3; axis++)
            {
                positions[filled++] = (float)vertex[axis];
            }
        }

        var minimum = new[] { positions[0], positions[1], positions[2] };
        var maximum = (float[])minimum.Clone();
        for (var index = 0; index < positions.Length; index++)
        {
            minimum[index % 3] = Math.Min(minimum[index % 3], positions[index]);
            maximum[index % 3] = Math.Max(maximum[index % 3], positions[index]);
        }

        var normals = Normals(positions, mesh.Faces);
        var layout = new GlbBufferLayout(mesh.Vertices.Count, mesh.Faces.Count, textureLength, minimum, maximum);
        var imageOffset = layout.ImageOffset;
        var binaryLength = layout.BinaryLength;
        var json = GlbDocumentWriter.Create(layout);
        var padding = (4 - json.Length % 4) % 4;
        var totalLength = 12L + 8 + json.Length + padding + 8 + binaryLength;
        if (totalLength > uint.MaxValue)
        {
            throw new EchoException("GLB exceeds the format's 4 GB limit.");
        }

        fileOperations.AtomicWrite(output, stream =>
        {
            using var glb = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
            glb.Write(0x46546c67u);
            glb.Write(2u);
            glb.Write((uint)totalLength);
            glb.Write((uint)(json.Length + padding));
            glb.Write(0x4e4f534au);
            glb.Write(json);
            for (var i = 0; i < padding; i++)
            {
                glb.Write((byte)32);
            }

            glb.Write((uint)binaryLength);
            glb.Write(0x004e4942u);
            foreach (var value in positions)
            {
                glb.Write(value);
            }

            foreach (var uv in uvs)
            {
                glb.Write((float)uv[0]);
                glb.Write((float)uv[1]);
            }

            foreach (var face in mesh.Faces)
            {
                glb.Write((uint)face[0]);
                glb.Write((uint)face[1]);
                glb.Write((uint)face[2]);
            }

            foreach (var value in normals)
            {
                glb.Write(value);
            }

            texture.CopyTo(stream);
            for (var i = imageOffset + (long)textureLength; i < binaryLength; i++)
            {
                glb.Write((byte)0);
            }
        });
    }

    // Viewers draw the model unlit; the normals are exported for collision and hit testing.
    private float[] Normals(float[] positions, IList<int[]> faces)
    {
        var vertices = (uint)(positions.Length / 3);
        var builder = new VertexNormalBuilder(positions);
        foreach (var face in faces)
        {
            var outside = (uint)face[0] >= vertices || (uint)face[1] >= vertices || (uint)face[2] >= vertices;
            if (outside)
            {
                throw new EchoException("Invalid mesh/UV data.");
            }

            builder.Add(face[0], face[1], face[2]);
        }

        return builder.Build();
    }

    public bool HasCurrentProfile(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        var validHeader = stream.Length >= 20 && reader.ReadUInt32() == 0x46546c67 && reader.ReadUInt32() == 2
            && reader.ReadUInt32() == stream.Length;
        if (!validHeader)
        {
            return false;
        }

        var jsonLength = reader.ReadInt32();
        if (reader.ReadUInt32() != 0x4e4f534a || jsonLength < 2 || jsonLength > stream.Length - stream.Position)
        {
            return false;
        }

        using var document = JsonDocument.Parse(reader.ReadBytes(jsonLength));
        var root = document.RootElement;
        var hasNormals = root.TryGetProperty("meshes", out var meshes) && meshes.GetArrayLength() > 0
            && meshes[0].TryGetProperty("primitives", out var primitives) && primitives.GetArrayLength() > 0
            && primitives[0].TryGetProperty("attributes", out var attributes)
            && attributes.TryGetProperty("NORMAL", out _);
        var unlit = root.TryGetProperty("materials", out var materials) && materials.GetArrayLength() > 0
            && materials[0].TryGetProperty("extensions", out var extensions)
            && extensions.TryGetProperty("KHR_materials_unlit", out _);
        return hasNormals && unlit;
    }

    private Dimensions ImageDimensions(byte[] data)
    {
        if (data.Length > 24 && data[0] == 137 && data[1] == 80 && data[2] == 78 && data[3] == 71)
        {
            return new Dimensions(System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16, 4)), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20, 4)));
        }

        if (data.Length < 4 || data[0] != 255 || data[1] != 216)
        {
            return new Dimensions(null, null);
        }

        var offset = 2;
        while (offset + 4 <= data.Length)
        {
            if (data[offset++] != 255)
            {
                break;
            }

            while (offset < data.Length && data[offset] == 255)
            {
                offset++;
            }

            if (offset + 2 >= data.Length)
            {
                break;
            }

            var marker = data[offset++];
            if (marker is 0xd9 or 0xda)
            {
                break;
            }

            var length = (data[offset] << 8) | data[offset + 1];
            if (length < 2 || offset + length > data.Length)
            {
                break;
            }

            if (marker is >= 0xc0 and <= 0xcf && marker is not (0xc4 or 0xc8 or 0xcc) && length >= 7)
            {
                return new Dimensions((data[offset + 5] << 8) | data[offset + 6], (data[offset + 3] << 8) | data[offset + 4]);
            }

            offset += length;
        }

        return new Dimensions(null, null);
    }

    public object Inspect(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        if (reader.ReadUInt32() != 0x46546c67 || reader.ReadUInt32() != 2)
        {
            throw new EchoException("Not a GLB 2.0 file.");
        }

        var length = reader.ReadUInt32();
        if (length != stream.Length)
        {
            throw new EchoException("GLB length mismatch.");
        }

        var jsonLength = reader.ReadInt32();
        if (reader.ReadUInt32() != 0x4e4f534a || jsonLength < 2 || jsonLength > stream.Length - stream.Position)
        {
            throw new EchoException("Invalid GLB JSON chunk.");
        }

        using var document = JsonDocument.Parse(reader.ReadBytes(jsonLength));
        var root = document.RootElement;
        var binaryOffset = stream.Position + 8;
        if (stream.Position + 8 > stream.Length)
        {
            throw new EchoException("Missing GLB binary chunk.");
        }

        var binaryLength = reader.ReadUInt32();
        var binaryType = reader.ReadUInt32();
        if (binaryType != 0x004e4942 || binaryOffset + binaryLength > stream.Length)
        {
            throw new EchoException("Invalid GLB binary chunk.");
        }

        var textures = new List<object>();
        if (root.TryGetProperty("images", out var imageList))
        {
            foreach (var image in imageList.EnumerateArray())
            {
                if (!image.TryGetProperty("bufferView", out var viewIndex))
                {
                    textures.Add(new
                    {
                        external = true
                    });
                    continue;
                }

                var view = root.GetProperty("bufferViews")[viewIndex.GetInt32()];
                var offset = view.TryGetProperty("byteOffset", out var offsetValue) ? offsetValue.GetInt64() : 0;
                var size = view.GetProperty("byteLength").GetInt32();
                if (offset < 0 || size < 0 || offset + size > binaryLength)
                {
                    throw new EchoException("Image lies outside the GLB binary buffer.");
                }

                stream.Position = binaryOffset + offset;
                var data = reader.ReadBytes(size);
                var dimensions = ImageDimensions(data);
                textures.Add(new
                {
                    mimeType = image.TryGetProperty("mimeType", out var mime) ? mime.GetString() : null,
                    bytes = size,
                    dimensions.Width,
                    dimensions.Height
                });
            }
        }

        var faces = 0;
        var vertices = 0;
        var bounds = new List<object>();
        foreach (var mesh in root.GetProperty("meshes").EnumerateArray())
        {
            foreach (var primitive in mesh.GetProperty("primitives").EnumerateArray())
            {
                var position = root.GetProperty("accessors")[primitive.GetProperty("attributes").GetProperty("POSITION").GetInt32()];
                var count = position.GetProperty("count").GetInt32();
                vertices += count;
                faces += primitive.TryGetProperty("indices", out var index) ? root.GetProperty("accessors")[index.GetInt32()].GetProperty("count").GetInt32() / 3 : count / 3;
                bounds.Add(new
                {
                    min = position.TryGetProperty("min", out var min) ? min.Clone() : (JsonElement?)null,
                    max = position.TryGetProperty("max", out var max) ? max.Clone() : (JsonElement?)null
                });
            }
        }

        return new
        {
            schemaVersion = 1,
            path = Path.GetFullPath(path),
            bytes = length,
            vertices,
            faces,
            bounds,
            images = textures.Count,
            textures,
            note = "Raw accessor bounds; scene-node transforms and compression must be considered for geometric comparison."
        };
    }
}
