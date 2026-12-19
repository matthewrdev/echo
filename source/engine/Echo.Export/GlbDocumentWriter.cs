using System.Text.Json;

namespace Echo.Export;

public static class GlbDocumentWriter
{
    public static byte[] Create(GlbBufferLayout layout, bool png = false)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("asset");
            writer.WriteString("version", "2.0");
            writer.WriteString("generator", "Echo 0.1 experimental");
            writer.WriteEndObject();
            writer.WriteStartArray("extensionsUsed");
            writer.WriteStringValue("KHR_materials_unlit");
            writer.WriteEndArray();
            writer.WriteNumber("scene", 0);
            writer.WriteStartArray("scenes");
            writer.WriteStartObject();
            writer.WriteStartArray("nodes");
            writer.WriteNumberValue(0);
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteStartArray("nodes");
            writer.WriteStartObject();
            writer.WriteNumber("mesh", 0);
            writer.WriteString("name", "Echo cliff");
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteStartArray("meshes");
            writer.WriteStartObject();
            writer.WriteStartArray("primitives");
            writer.WriteStartObject();
            writer.WriteStartObject("attributes");
            writer.WriteNumber("POSITION", 0);
            writer.WriteNumber("NORMAL", 3);
            writer.WriteNumber("TEXCOORD_0", 1);
            writer.WriteEndObject();
            writer.WriteNumber("indices", 2);
            writer.WriteNumber("material", 0);
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndArray();
            WriteMaterial(writer, png);
            writer.WriteStartArray("buffers");
            writer.WriteStartObject();
            writer.WriteNumber("byteLength", layout.BinaryLength);
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteStartArray("bufferViews");
            WriteBufferView(writer, 0, layout.UvOffset, 34962);
            WriteBufferView(writer, layout.UvOffset, layout.IndexOffset - layout.UvOffset, 34962);
            WriteBufferView(writer, layout.IndexOffset, layout.NormalOffset - layout.IndexOffset, 34963);
            WriteBufferView(writer, layout.NormalOffset, layout.ImageOffset - layout.NormalOffset, 34962);
            // The image stays the last view so the glTF export can split it from the mesh bytes.
            WriteBufferView(writer, layout.ImageOffset, layout.TextureLength, null);
            writer.WriteEndArray();
            writer.WriteStartArray("accessors");
            WriteAccessor(writer, 0, 5126, layout.Vertices, "VEC3", layout.Minimum, layout.Maximum);
            WriteAccessor(writer, 1, 5126, layout.Vertices, "VEC2");
            WriteAccessor(writer, 2, 5125, checked(layout.Faces * 3), "SCALAR");
            WriteAccessor(writer, 3, 5126, layout.Vertices, "VEC3");
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    private static void WriteMaterial(Utf8JsonWriter writer, bool png)
    {
        writer.WriteStartArray("materials");
        writer.WriteStartObject();
        writer.WriteBoolean("doubleSided", true);
        writer.WriteStartObject("pbrMetallicRoughness");
        writer.WriteStartObject("baseColorTexture");
        writer.WriteNumber("index", 0);
        writer.WriteEndObject();
        writer.WriteNumber("metallicFactor", 0);
        writer.WriteNumber("roughnessFactor", 1);
        writer.WriteEndObject();
        // The atlas already holds the photographed light, so viewers draw it unshaded. The
        // metallic-roughness values remain as the fallback for viewers without the extension.
        writer.WriteStartObject("extensions");
        writer.WriteStartObject("KHR_materials_unlit");
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteStartArray("textures");
        writer.WriteStartObject();
        writer.WriteNumber("source", 0);
        writer.WriteNumber("sampler", 0);
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteStartArray("samplers");
        writer.WriteStartObject();
        writer.WriteNumber("magFilter", 9729);
        writer.WriteNumber("minFilter", 9987);
        writer.WriteNumber("wrapS", 33071);
        writer.WriteNumber("wrapT", 33071);
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteStartArray("images");
        writer.WriteStartObject();
        writer.WriteNumber("bufferView", 4);
        writer.WriteString("mimeType", png ? "image/png" : "image/jpeg");
        writer.WriteEndObject();
        writer.WriteEndArray();
    }

    private static void WriteBufferView(Utf8JsonWriter writer, int offset, int length, int? target)
    {
        writer.WriteStartObject();
        writer.WriteNumber("buffer", 0);
        writer.WriteNumber("byteOffset", offset);
        writer.WriteNumber("byteLength", length);
        if (target.HasValue)
        {
            writer.WriteNumber("target", target.Value);
        }

        writer.WriteEndObject();
    }

    private static void WriteAccessor(Utf8JsonWriter writer, int view, int component, int count, string type,
        float[]? minimum = null, float[]? maximum = null)
    {
        writer.WriteStartObject();
        writer.WriteNumber("bufferView", view);
        writer.WriteNumber("componentType", component);
        writer.WriteNumber("count", count);
        writer.WriteString("type", type);
        if (minimum != null && maximum != null)
        {
            writer.WriteStartArray("min");
            foreach (var value in minimum)
            {
                writer.WriteNumberValue(value);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("max");
            foreach (var value in maximum)
            {
                writer.WriteNumberValue(value);
            }

            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }
}
