using Echo.Export;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Projects;
using Echo.Storage.Artifacts;
using Echo.Texturing;
using Echo.Tiling;

namespace Echo.Pipeline.Tiles;

public sealed class TilePackageWriter : ITilePackageWriter
{
    private readonly IGlbWriter glb;
    private readonly IJsonCodec json;
    private readonly IFileOperations files;

    public TilePackageWriter(IGlbWriter glb, IJsonCodec json, IFileOperations files)
    {
        this.glb = glb;
        this.json = json;
        this.files = files;
    }

    public void Write(IProjectStore store, string texturePath, string directory, BulkDataSession session,
        bool validate, CancellationToken cancellation)
    {
        var source = store.PathFor(texturePath);
        var manifest = json.Read<TileManifest>(Path.Combine(source, "tiles.json"));
        Directory.CreateDirectory(directory);
        var root = WriteNode(source, directory, manifest.Root, session, validate, cancellation);
        files.AtomicJson(Path.Combine(directory, "guide-tiles.json"), manifest with
        {
            Root = root
        });
    }

    private TileNode WriteNode(string source, string directory, TileNode tile, BulkDataSession session,
        bool validate, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var folder = tile.Id == "root" ? source : Path.Combine(source, "tiles", tile.Id);
        var texture = json.Read<TextureResult>(Path.Combine(folder, "texture.json"));
        var mesh = session.Read<Surface>(Path.Combine(folder, texture.MeshFile!));
        var uvs = session.Read<TextureCoordinates>(Path.Combine(folder, texture.UvsFile));
        var output = Path.Combine(directory, tile.Uri);
        using (var atlas = File.OpenRead(Path.Combine(folder, "atlas.jpg")))
        {
            glb.Write(output, mesh, uvs.Values, atlas);
        }

        if (validate)
        {
            glb.Inspect(output);
        }

        var children = tile.Children.Select(child => WriteNode(source, directory, child, session, validate, cancellation)).ToArray();
        return tile with
        {
            Bytes = new FileInfo(output).Length,
            Children = children
        };
    }
}
