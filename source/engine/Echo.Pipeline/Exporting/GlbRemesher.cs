using Echo.Geometry;
using Echo.Export;
using Echo.Models;
using Echo.Simplification;
using Echo.Tiling;
using Echo.Texturing;
using SkiaSharp;

namespace Echo.Pipeline.Exporting;

public sealed class GlbRemesher : IGlbRemesher
{
    private readonly ITexturedGlbReader reader;
    private readonly IEdgeCollapse simplifier;
    private readonly IGlbWriter writer;
    private readonly IGlbCompressor compressor;
    private readonly IMeshTextureTransfer transfer;

    public GlbRemesher(ITexturedGlbReader reader, IEdgeCollapse simplifier, IGlbWriter writer, IGlbCompressor compressor,
        IMeshTextureTransfer transfer)
    {
        this.transfer = transfer;
        this.reader = reader;
        this.simplifier = simplifier;
        this.writer = writer;
        this.compressor = compressor;
    }

    public IReadOnlyList<ModelLodOutput> Run(string input, string destination, IReadOnlyList<RemeshLevel> levels,
        bool draco, int quality, CancellationToken cancellation, bool rebake = false, bool directoryOutput = false,
        double? minimumIslandRatio = null)
    {
        destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        if (Path.Exists(destination))
        {
            throw new EchoException("Choose a new output path. Existing files and directories are preserved.", 2);
        }

        var valid = levels.Count > 0 && levels.All(level => level.Triangles >= 4 && level.TextureSize > 0);
        if (!valid || quality is < 1 or > 100)
        {
            throw new EchoException("Expected at least four triangles, a positive texture size and JPEG quality 1–100.", 2);
        }

        var source = reader.Read(input, cancellation);
        using var bitmap = SKBitmap.Decode(source.Atlas) ?? throw new EchoException("Cannot decode the embedded texture.", 2);
        if (rebake)
        {
            source = source with
            {
                Mesh = WithoutDegenerates(source.Mesh, cancellation)
            };
        }

        if (minimumIslandRatio is double ratio)
        {
            source = MeshIslandFilter.Apply(source, ratio, cancellation);
        }

        var joined = rebake ? TileGeometryWeld.Join(source.Mesh, cancellation) : null;
        var parent = Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var stage = parent.CreateSubdirectory($".remesh-{Guid.NewGuid():N}");
        try
        {
            var outputs = new List<ModelLodOutput>();
            var batch = directoryOutput || levels.Count > 1;
            foreach (var level in levels)
            {
                cancellation.ThrowIfCancellationRequested();
                var file = batch ? $"{Path.GetFileNameWithoutExtension(input)}_{level.Name}.glb" : Path.GetFileName(destination);
                if (Path.GetFileName(file) != file)
                {
                    throw new EchoException("Invalid output level name.", 2);
                }

                var path = Path.Combine(stage.FullName, file);
                // Preserve the original atlas on preset levels that need no reduction.
                var bakeSource = batch && source.Mesh.Faces.Count <= level.Triangles ? null : joined;
                var count = WriteLevel(source, bitmap, level, path, quality, draco, bakeSource, cancellation, out var bits);
                outputs.Add(new ModelLodOutput(outputs.Count, level.Triangles, count, file, new FileInfo(path).Length)
                {
                    PositionBits = bits
                });
            }

            cancellation.ThrowIfCancellationRequested();
            if (batch)
            {
                Directory.Move(stage.FullName, destination);
            }
            else
            {
                File.Move(Path.Combine(stage.FullName, outputs[0].Uri), destination);
            }

            return outputs;
        }
        finally
        {
            if (Directory.Exists(stage.FullName))
            {
                Directory.Delete(stage.FullName, true);
            }
        }
    }

    private int WriteLevel(TexturedGlb source, SKBitmap bitmap, RemeshLevel level, string path, int quality,
        bool draco, Surface? joined, CancellationToken cancellation, out int? bits)
    {
        bits = null;
        var surface = source.Mesh;
        var coordinates = source.Uvs;
        byte[]? atlas = null;
        if (joined != null)
        {
            surface = joined.Faces.Count > level.Triangles
                ? simplifier.Reduce(joined, level.Triangles, cancellation) : joined;
            surface = WithoutDegenerates(surface, cancellation);
            var size = Math.Min(level.TextureSize, Math.Max(bitmap.Width, bitmap.Height));
            var baked = transfer.Bake(source.Mesh, source.Uvs, bitmap, surface, size, quality, cancellation);
            surface = baked.Mesh;
            coordinates = baked.Uvs;
            atlas = baked.Atlas;
        }
        else if (surface.Faces.Count > level.Triangles)
        {
            var reduced = new List<double[]>();
            var locked = TileGeometry.BoundaryVertices(surface, cancellation);
            surface = simplifier.ReduceTextured(surface, level.Triangles, coordinates, locked, reduced, cancellation);
            coordinates = reduced;
        }

        var intermediate = draco ? path + ".raw" : path;
        writer.Write(intermediate, surface, coordinates, atlas ?? Resize(bitmap, level.TextureSize, quality));
        if (draco)
        {
            // A second position quantization can collapse short edges on previously compressed inputs.
            bits = compressor.CompressRemesh(intermediate, path, level.PositionBits, level.ExactPositions);
            File.Delete(intermediate);
        }

        return surface.Faces.Count;
    }

    private Surface WithoutDegenerates(Surface mesh, CancellationToken cancellation)
    {
        var cleaned = new Surface { Vertices = mesh.Vertices };
        foreach (var face in mesh.Faces)
        {
            cancellation.ThrowIfCancellationRequested();
            var a = new V3(mesh.Vertices[face[0]]);
            var ab = new V3(mesh.Vertices[face[1]]) - a;
            var ac = new V3(mesh.Vertices[face[2]]) - a;
            var extent = Math.Max(ab.Dot(ab), ac.Dot(ac));
            if (ab.Cross(ac).Length > extent * 1e-7)
            {
                cleaned.Faces.Add(face);
            }
        }

        if (cleaned.Faces.Count == 0)
        {
            throw new EchoException("Rebaking requires non-degenerate triangles.", 2);
        }

        return cleaned;
    }

    private byte[] Resize(SKBitmap bitmap, int limit, int quality)
    {
        var scale = Math.Min(1, (double)limit / Math.Max(bitmap.Width, bitmap.Height));
        var width = Math.Max(1, (int)Math.Round(bitmap.Width * scale));
        var height = Math.Max(1, (int)Math.Round(bitmap.Height * scale));
        using var resized = scale < 1
            ? bitmap.Resize(new SKImageInfo(width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
                ?? throw new EchoException("Texture resizing failed.")
            : null;
        using var jpeg = (resized ?? bitmap).Encode(SKEncodedImageFormat.Jpeg, quality)
            ?? throw new EchoException("Texture encoding failed.");
        return jpeg.ToArray();
    }
}
