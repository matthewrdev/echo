using Echo.Models;
using Echo.Storage.Journals;

namespace Echo.Projects;

internal static class TextureRestorationCodec
{
    public static TextureRestorationPainting Read(BinaryReader reader) => new()
    {
        AlignmentArtifact = reader.ReadString(),
        Strokes = reader.ReadArray(() => new TextureRestorationStroke
        {
            SourceImageId = reader.ReadString(),
            Strength = reader.ReadDouble(),
            Samples = reader.ReadArray(() => new TextureBrushSample
            {
                Centre = reader.ReadArray(reader.ReadDouble),
                Normal = reader.ReadArray(reader.ReadDouble),
                Radius = reader.ReadDouble(),
                Depth = reader.ReadDouble()
            }).ToList()
        }).ToList()
    };

    public static void Write(BinaryWriter writer, TextureRestorationPainting painting)
    {
        writer.Write(painting.AlignmentArtifact);
        writer.WriteCollection(painting.Strokes, stroke =>
        {
            writer.Write(stroke.SourceImageId);
            writer.Write(stroke.Strength);
            writer.WriteCollection(stroke.Samples, sample =>
            {
                writer.WriteCollection(sample.Centre, writer.Write);
                writer.WriteCollection(sample.Normal, writer.Write);
                writer.Write(sample.Radius);
                writer.Write(sample.Depth);
            });
        });
    }
}
