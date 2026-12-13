using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Echo.Infrastructure;
using Echo.Models;

namespace Echo.Export;

public sealed class GlbMetadataWriter : IGlbMetadataWriter
{
    private readonly IAtomicFileWriter files;

    public GlbMetadataWriter(IAtomicFileWriter files)
    {
        this.files = files;
    }

    public void Write(string source, string destination, EchoGlbMetadata? metadata)
    {
        files.AtomicWrite(destination, output =>
        {
            using var input = File.OpenRead(source);
            using var reader = new BinaryReader(input, Encoding.UTF8, leaveOpen: true);
            if (input.Length < 20 || reader.ReadUInt32() != 0x46546c67 || reader.ReadUInt32() != 2
                || reader.ReadUInt32() != input.Length)
            {
                throw new EchoException("Invalid GLB header.", 2);
            }

            var jsonLength = reader.ReadUInt32();
            var validJson = jsonLength <= 16 * 1024 * 1024 && jsonLength % 4 == 0
                && jsonLength <= input.Length - 20;
            if (!validJson || reader.ReadUInt32() != 0x4e4f534a)
            {
                throw new EchoException("Invalid or oversized GLB JSON chunk.", 2);
            }

            var root = JsonNode.Parse(reader.ReadBytes((int)jsonLength)) as JsonObject
                ?? throw new EchoException("Invalid GLB document.", 2);
            var extras = root["extras"] as JsonObject;
            if (metadata == null && extras?.ContainsKey("echo") != true)
            {
                input.Position = 0;
                input.CopyTo(output);
                return;
            }

            if (metadata != null)
            {
                if (root["extras"] != null && extras == null)
                {
                    throw new EchoException("Cannot add Echo metadata to non-object GLB extras.", 2);
                }

                extras ??= new JsonObject();
                root["extras"] = extras;
                metadata.Quality.TriangleCount = TriangleCount(root);
                var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
                {
                    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
                };
                extras["echo"] = JsonSerializer.SerializeToNode(metadata, options);
            }
            else if (extras != null)
            {
                extras.Remove("echo");
                if (extras.Count == 0)
                {
                    root.Remove("extras");
                }
            }

            var json = Encoding.UTF8.GetBytes(root.ToJsonString());
            var padding = (4 - json.Length % 4) % 4;
            var remaining = input.Length - input.Position;
            var total = 20L + json.Length + padding + remaining;
            if (total > uint.MaxValue)
            {
                throw new EchoException("Metadata would exceed the GLB size limit.", 2);
            }

            using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
            writer.Write(0x46546c67u);
            writer.Write(2u);
            writer.Write((uint)total);
            writer.Write((uint)(json.Length + padding));
            writer.Write(0x4e4f534au);
            writer.Write(json);
            for (var i = 0; i < padding; i++)
            {
                writer.Write((byte)32);
            }

            input.CopyTo(output);
        });
    }

    private long? TriangleCount(JsonObject root)
    {
        if (root["meshes"] is not JsonArray meshes || root["accessors"] is not JsonArray accessors)
        {
            return null;
        }

        long count = 0;
        foreach (var mesh in meshes)
        {
            if (mesh?["primitives"] is not JsonArray primitives)
            {
                return null;
            }

            foreach (var primitive in primitives)
            {
                if ((primitive?["mode"]?.GetValue<int>() ?? 4) != 4 || primitive?["indices"] == null)
                {
                    return null;
                }

                var index = primitive["indices"]!.GetValue<int>();
                if (index < 0 || index >= accessors.Count)
                {
                    throw new EchoException("Invalid GLB index accessor.", 2);
                }

                count += (accessors[index]?["count"]?.GetValue<long>() ?? 0) / 3;
            }
        }

        return count;
    }
}
