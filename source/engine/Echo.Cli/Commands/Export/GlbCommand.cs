using Echo.Export;
using Echo.Models;
using SkiaSharp;

namespace Echo.Cli.Commands.Export;

public sealed class GlbCommand : ICliCommand
{
    private readonly IGlbWriter glbWriter;
    private readonly IGlbCompressor glbCompressor;
    private readonly ITexturedGlbReader reader;
    private readonly ICommandOutput output;

    public GlbCommand(IGlbWriter glbWriter, IGlbCompressor glbCompressor, ITexturedGlbReader reader, ICommandOutput output)
    {
        this.glbWriter = glbWriter;
        this.glbCompressor = glbCompressor;
        this.reader = reader;
        this.output = output;
    }

    public IReadOnlyCollection<string> Names => ["combine-glb", "triangles-glb", "inspect-glb", "compare-glb", "compress-glb", "decode-glb"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("combine-glb", "combine-glb INPUT OUTPUT.glb [--weld-distance D] [--atlas-size N] [--jpeg-quality 1..100]",
            "Flatten static GLB, OBJ or PLY geometry into a single base colour atlas. Rebuild normals and discard other material channels."),
        new("triangles-glb", "triangles-glb FILE NEW_OUTPUT [--ignore-node-rotations]",
            "Write world-space triangles as nine little-endian float32 values per face, without a header."),
        new("inspect-glb",
            "inspect-glb FILE",
            "Read mesh and texture properties from a GLB."),
        new("compare-glb",
            "compare-glb FILE REFERENCE",
            "Compare exported model properties against a reference GLB."),
        new("decode-glb",
            "decode-glb ECHO_GLB NEW_OUTPUT",
            "Write a plain GLB for geometry analysis. Applies node transforms and rebuilds normals without simplifying."),
        new("compress-glb",
            "compress-glb ECHO_GLB OUTPUT [--jpeg-quality QUALITY]",
            "Write a Draco GLB from an Echo export after verifying decoded UV triangle counts."),
    ];

    public int Execute(Arguments arguments)
    {
        if (arguments.Words[0] == "combine-glb")
        {
            return Combine(arguments);
        }

        if (arguments.Words[0] == "triangles-glb")
        {
            return Triangles(arguments);
        }

        if (arguments.Words[0] == "decode-glb")
        {
            return Decode(arguments);
        }

        if (arguments.Words[0] == "compress-glb")
        {
            return Compress(arguments);
        }

        var inspection = glbWriter.Inspect(arguments.RequiredWord(1));
        if (arguments.Words[0] == "inspect-glb")
        {
            output.Write(inspection);
        }
        else
        {
            output.Write(new
            {
                output = inspection,
                reference = glbWriter.Inspect(arguments.RequiredWord(2)),
                comparison = "Structural summary only; coordinate frames have not been registered."
            });
        }

        return 0;
    }

    private int Combine(Arguments arguments)
    {
        var unknown = arguments.Options.Keys.Any(key => key is not ("atlas-size" or "weld-distance" or "jpeg-quality" or "json"));
        if (arguments.Words.Count != 3 || unknown)
        {
            throw new EchoException("Use combine-glb INPUT NEW_OUTPUT.glb.", 2);
        }

        var path = Path.GetFullPath(arguments.RequiredWord(2));
        if (Path.Exists(path))
        {
            throw new EchoException("Choose a new output file.", 2);
        }

        var atlas = arguments.Options.ContainsKey("atlas-size") ? arguments.Int("atlas-size", 0) : 0;
        double? distance = arguments.Options.ContainsKey("weld-distance") ? arguments.Number("weld-distance") : null;
        var model = reader.Combine(arguments.RequiredWord(1), atlas, distance);
        var image = model.Atlas;
        if (arguments.Options.ContainsKey("jpeg-quality"))
        {
            var quality = arguments.Int("jpeg-quality", 0);
            if (quality > 100)
            {
                throw new EchoException("JPEG quality must be 1–100.", 2);
            }

            using var decoded = SKBitmap.Decode(image) ?? throw new EchoException("Invalid image.", 2);
            using var jpeg = decoded.Encode(SKEncodedImageFormat.Jpeg, quality);
            image = jpeg.ToArray();
        }

        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            glbWriter.Write(temp, model.Mesh, model.Uvs, image);
            File.Move(temp, path);
            output.Write(new
            {
                path,
                triangles = model.Mesh.Faces.Count
            });
            return 0;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private int Triangles(Arguments arguments)
    {
        if (arguments.Words.Count != 3 || arguments.Options.Keys.Any(name => name is not ("ignore-node-rotations" or "json")))
        {
            throw new EchoException("Use triangles-glb FILE NEW_OUTPUT [--ignore-node-rotations].", 2);
        }

        var path = Path.GetFullPath(arguments.RequiredWord(2));
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                reader.WriteTriangles(arguments.RequiredWord(1), stream, arguments.Options.ContainsKey("ignore-node-rotations"));
                if (stream.Length == 0)
                {
                    throw new EchoException("No triangles found in the active scene.", 2);
                }
            }

            File.Move(temp, path);
            output.Write(new
            {
                path,
                triangles = new FileInfo(path).Length / 36
            });
            return 0;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private int Decode(Arguments arguments)
    {
        if (arguments.Words.Count != 3 || arguments.Options.Keys.Any(name => name != "json"))
        {
            throw new EchoException("Use decode-glb ECHO_GLB NEW_OUTPUT.", 2);
        }

        var destination = Path.GetFullPath(arguments.RequiredWord(2));
        if (Path.Exists(destination))
        {
            throw new EchoException("Choose a new output path.", 2);
        }

        var model = reader.Read(arguments.RequiredWord(1), CancellationToken.None);
        var jpeg = model.Atlas.AsSpan().StartsWith(new byte[] { 0xff, 0xd8 });
        var png = model.Atlas.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        if (!jpeg && !png)
        {
            throw new EchoException("Expected an Echo GLB with an embedded JPEG or PNG atlas.", 2);
        }

        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".decode-{Guid.NewGuid():N}.glb");
        try
        {
            glbWriter.Write(temporary, model.Mesh, model.Uvs, model.Atlas);
            File.Move(temporary, destination);
        }
        finally
        {
            File.Delete(temporary);
        }

        output.Write(new
        {
            path = destination,
            triangles = model.Mesh.Faces.Count
        });
        return 0;
    }

    private int Compress(Arguments arguments)
    {
        var invalidArguments = arguments.Words.Count != 3
            || arguments.Options.Keys.Any(name => name is not ("jpeg-quality" or "json"));
        if (invalidArguments)
        {
            throw new EchoException("Use compress-glb ECHO_GLB OUTPUT [--jpeg-quality QUALITY].", 2);
        }

        int? quality = null;
        if (arguments.Options.ContainsKey("jpeg-quality"))
        {
            var value = arguments.Int("jpeg-quality", 101);
            if (value > 100)
            {
                throw new EchoException("--jpeg-quality must be between 1 and 100.", 2);
            }

            quality = value;
        }

        var source = arguments.RequiredWord(1);
        var destination = arguments.RequiredWord(2);
        var uvBits = glbCompressor.Compress(source, destination, quality);
        output.Write(new
        {
            path = Path.GetFullPath(destination),
            uvBits,
            bytes = new FileInfo(destination).Length
        });
        return 0;
    }
}
