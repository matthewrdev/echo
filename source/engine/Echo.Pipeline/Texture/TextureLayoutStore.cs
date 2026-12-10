using System.Text;
using Echo.Infrastructure;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Texturing.Layout;
using SkiaSharp;

namespace Echo.Pipeline.Texture;

public sealed class TextureLayoutStore : ITextureLayoutStore
{
    private const int LayoutV3 = 0x33594c54;
    private const int LayoutV2 = 0x32594c54;
    private const int LayoutV1 = 0x31594c54;
    private readonly IFileOperations files;

    public TextureLayoutStore(IFileOperations files)
    {
        this.files = files;
    }

    public void Write(string path, TextureLayout layout, CancellationToken cancellation)
    {
        files.AtomicWrite(path, stream =>
        {
            using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
            writer.Write(LayoutV3);
            writer.Write(layout.MinimumAtlasSize);
            writer.Write(layout.GutterPixels);
            writer.Write(layout.VegetationChartCount);
            writer.Write(layout.TexelsPerWorldUnit);
            writer.Write(layout.BaselineTexelsPerWorldUnit);
            writer.Write(layout.Patches.Count);
            foreach (var patch in layout.Patches)
            {
                cancellation.ThrowIfCancellationRequested();
                writer.Write(patch.QuarterTurns);
                writer.Write(EncodeClass(patch.Vegetation));
                writer.Write(EncodeClass(patch.Inferred));
                WriteRect(writer, patch.Bounds);
                WriteRect(writer, patch.AtlasBounds);
                writer.Write(patch.Faces.Count);
                for (var index = 0; index < patch.Faces.Count; index++)
                {
                    writer.Write(patch.Faces[index]);
                    foreach (var vertex in patch.Triangles[index])
                    {
                        writer.Write(vertex);
                    }
                }

                writer.Write(patch.Coordinates.Count);
                foreach (var coordinate in patch.Coordinates)
                {
                    writer.Write(coordinate.Key);
                    writer.Write(patch.SourceVertex(coordinate.Key));
                    writer.Write(coordinate.Value[0]);
                    writer.Write(coordinate.Value[1]);
                }
            }
        });
    }

    public TextureLayout Read(string path, Surface mesh, CancellationToken cancellation)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        var version = reader.ReadInt32();
        if (version is not (LayoutV1 or LayoutV2 or LayoutV3))
        {
            throw new InvalidDataException("Unsupported texture layout checkpoint.");
        }

        var atlasSize = reader.ReadInt32();
        var gutter = reader.ReadInt32();
        var vegetationCount = reader.ReadInt32();
        var scale = reader.ReadDouble();
        var baseline = reader.ReadDouble();
        var count = ReadCount(reader, mesh.Faces.Count);
        var patches = new TexturePatch[count];
        var remainingFaces = mesh.Faces.Count;
        var seen = new bool[mesh.Faces.Count];
        var geometry = new SurfaceGeometryReader(mesh);
        for (var index = 0; index < count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var patch = new TexturePatch
            {
                QuarterTurns = reader.ReadInt32(),
                Vegetation = version == LayoutV3 ? ReadClass(reader) : null,
                Inferred = version == LayoutV3 ? ReadClass(reader) : null,
                Bounds = ReadRect(reader),
                AtlasBounds = ReadRect(reader)
            };
            var faces = ReadCount(reader, remainingFaces);
            patch.Faces.EnsureCapacity(faces);
            patch.Triangles.EnsureCapacity(faces);
            for (var entry = 0; entry < faces; entry++)
            {
                var face = ReadCount(reader, mesh.Faces.Count - 1);
                if (seen[face])
                {
                    throw new InvalidDataException("Texture layout repeats a surface face.");
                }

                seen[face] = true;
                patch.Faces.Add(face);
                patch.Triangles.Add(version == LayoutV1 ? mesh.Faces[face]
                    : [ReadCount(reader, int.MaxValue), ReadCount(reader, int.MaxValue), ReadCount(reader, int.MaxValue)]);
            }

            remainingFaces -= faces;
            var vertices = ReadCount(reader, (int)Math.Min(version == LayoutV1 ? mesh.Vertices.Count : int.MaxValue, (long)faces * 3));
            patch.Coordinates.EnsureCapacity(vertices);
            for (var entry = 0; entry < vertices; entry++)
            {
                var vertex = ReadCount(reader, version == LayoutV1 ? mesh.Vertices.Count - 1 : int.MaxValue);
                if (version != LayoutV1)
                {
                    if (!patch.SourceVertices.TryAdd(vertex, ReadCount(reader, mesh.Vertices.Count - 1)))
                    {
                        throw new InvalidDataException("Texture layout repeats a UV vertex.");
                    }
                }

                var u = reader.ReadDouble();
                var v = reader.ReadDouble();
                if (!double.IsFinite(u) || !double.IsFinite(v) || !patch.Coordinates.TryAdd(vertex, [u, v]))
                {
                    throw new InvalidDataException("Invalid texture layout coordinates.");
                }
            }

            if (patch.Triangles.Any(triangle => triangle.Any(vertex => !patch.Coordinates.ContainsKey(vertex))))
            {
                throw new InvalidDataException("Texture layout triangle references a missing UV vertex.");
            }

            for (var face = 0; face < patch.Faces.Count; face++)
            {
                cancellation.ThrowIfCancellationRequested();
                var original = geometry.Face(patch.Faces[face]);
                for (var corner = 0; corner < 3; corner++)
                {
                    var source = patch.SourceVertex(patch.Triangles[face][corner]);
                    var expected = original[corner];
                    if (source != expected && geometry.Vertex(source) != geometry.Vertex(expected))
                    {
                        throw new InvalidDataException("Texture layout UV topology does not match its surface face.");
                    }
                }
            }

            patches[index] = patch;
        }

        if (remainingFaces != 0 || stream.Position != stream.Length)
        {
            throw new InvalidDataException("Texture layout does not cover the saved mesh.");
        }

        return new TextureLayout
        {
            MinimumAtlasSize = atlasSize,
            GutterPixels = gutter,
            VegetationChartCount = vegetationCount,
            TexelsPerWorldUnit = scale,
            BaselineTexelsPerWorldUnit = baseline,
            Patches = patches
        };
    }

    private byte EncodeClass(bool? value) => value.HasValue ? (byte)(value.Value ? 2 : 1) : (byte)0;

    private bool? ReadClass(BinaryReader reader) => reader.ReadByte() switch
    {
        0 => null,
        1 => false,
        2 => true,
        _ => throw new InvalidDataException("Invalid texture layout allocation class.")
    };

    private int ReadCount(BinaryReader reader, int maximum)
    {
        var value = reader.ReadInt32();
        if (value < 0 || value > maximum)
        {
            throw new InvalidDataException("Texture layout record is outside the saved mesh.");
        }

        return value;
    }

    private void WriteRect(BinaryWriter writer, SKRect rect)
    {
        writer.Write(rect.Left);
        writer.Write(rect.Top);
        writer.Write(rect.Right);
        writer.Write(rect.Bottom);
    }

    private SKRect ReadRect(BinaryReader reader) =>
        new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
}
