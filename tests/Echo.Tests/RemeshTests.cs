using Echo.Export;
using Echo.Geometry;
using Echo.Meshing;
using Echo.Models;
using Echo.Pipeline.Exporting;
using SkiaSharp;

namespace Echo.Tests;

public sealed class RemeshTests
{
    private readonly IGlbWriter writer;
    private readonly ITexturedGlbReader reader;
    private readonly IGlbRemesher remesher;
    private readonly IMeshRaycasterFactory raycasters;

    public RemeshTests(IGlbWriter writer, ITexturedGlbReader reader, IGlbRemesher remesher, IMeshRaycasterFactory raycasters)
    {
        this.writer = writer;
        this.reader = reader;
        this.remesher = remesher;
        this.raycasters = raycasters;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Mesh imports pack different materials and read geometry without a project", Combine);
        tests.Run("Island cleanup preserves UV seams and compacts the mesh", CleanIslands);
        tests.Run("Standalone remesh reduces a textured grid and preserves its boundary and aspect ratio", Reduce);
        tests.Run("Rebaking crosses UV seams and transfers the original surface colours", Rebake);
        tests.Run("Texture transfer prefers the matching side of a thin overhang", Overhang);
        tests.Run("Standalone remesh leaves existing outputs and malformed inputs untouched", Protection);
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
        {
            tests.Run("Remeshing uses smaller Draco positions and falls back for short edges", CompressionGuard);
            tests.Run("Draco levels can be reopened and remeshed without a project", RoundTrip);
        }
    }

    private void Combine()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(directory.FullName, "wall.obj");
            File.WriteAllText(Path.Combine(directory.FullName, "wall.mtl"), "newmtl a\nKd 1 0 0\nnewmtl b\nKd 0 0 1\n");
            File.WriteAllText(file, "mtllib wall.mtl\nv 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nusemtl a\nf 1 2 3\nusemtl b\nf -4 -2 -1\n");
            var model = reader.Combine(file, 64, .001);
            Check(model.Mesh.Faces.Count == 2, "Lost an OBJ triangle.");
            using var image = SKBitmap.Decode(model.Atlas);
            var colours = model.Uvs.Select(uv => image.GetPixel((int)(uv[0] * image.Width), (int)(uv[1] * image.Height))).ToHashSet();
            Check(colours.SetEquals([SKColors.Blue, SKColors.Red]), "Atlas did not preserve both colours.");
            var output = Path.Combine(directory.FullName, "wall.glb");
            writer.Write(output, model.Mesh, model.Uvs, model.Atlas);
            using var stream = new MemoryStream();
            reader.WriteTriangles(output, stream, false);
            Check(stream.Length == 72, "Unexpected packed triangle stream.");

            var ply = Path.Combine(directory.FullName, "wall.ply");
            File.WriteAllText(ply, "ply\nformat ascii 1.0\nelement vertex 4\nproperty float x\nproperty float y\nproperty float z\n"
                + "element face 1\nproperty list uchar int vertex_indices\nend_header\n0 0 0\n1 0 0\n1 1 0\n0 1 0\n4 0 1 2 3\n");
            Check(reader.Combine(ply, 0, null).Mesh.Faces.Count == 2, "Expected two triangles from a quad.");
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private void CleanIslands()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var source = Path.Combine(directory.FullName, "parts.glb");
            var mesh = new Surface
            {
                Vertices =
                [
                    [0, 0, 0], [1, 0, 0], [1, 1, 0],
                    [0, 0, 0], [1, 1, 0], [0, 1, 0],
                    [9, 0, 0], [10, 0, 0], [10, 1, 0]
                ],
                Faces = [[0, 1, 2], [3, 4, 5], [6, 7, 8]]
            };
            using var image = new SKBitmap(8, 8);
            image.Erase(SKColors.Red);
            using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 90);
            writer.Write(source, mesh, mesh.Vertices.Select((_, i) => new double[] { i / 10.0, 0 }).ToList(), jpeg.ToArray());
            var path = Path.Combine(directory.FullName, "clean.glb");
            RemeshLevel[] levels = [new("test", 10, 8)];
            var original = remesher.Run(source, path + ".original", levels, false, 90, default);
            Check(original.Single().Triangles == 3, "Cleanup must be opt-in.");
            remesher.Run(source, path, levels, false, 90, default, minimumIslandRatio: 1);
            var result = reader.Read(path, default);
            Check(result.Mesh.Faces.Count == 2, "Lost a face across the UV seam or retained a floater.");
            Check(result.Mesh.Vertices.All(v => v[0] <= 1), "Orphaned vertices changed the bounds.");
            Check(result.Uvs.Select(uv => uv[0]).Distinct().Count() == 6, "Welded separate UV coordinates.");
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private void Overhang()
    {
        var mesh = new Surface();
        foreach (var z in new[] { 0.0, 0.01 })
        {
            mesh.Vertices.Add([0, 0, z]);
            mesh.Vertices.Add([1, 0, z]);
            mesh.Vertices.Add([0, 1, z]);
        }

        mesh.Faces.Add([0, 2, 1]);
        mesh.Faces.Add([3, 4, 5]);
        using var index = raycasters.Create(mesh, CancellationToken.None);
        var sample = new V3(.2, .2, .001);
        var up = new V3(0, 0, 1);
        Check(index.Nearest(sample, .1).Face == 0, "Expected closer underside.");
        Check(index.Nearest(sample, .1, up).Face == 1, "Selected underside for an upward-facing sample.");
        Check(index.Nearest(sample, .005, up).Face == -1, "Ignored search radius.");
    }

    private string Grid(string folder, bool shortEdge = false)
    {
        var mesh = new Surface();
        var uvs = new List<double[]>();
        for (var y = 0; y <= 12; y++)
        {
            for (var x = 0; x <= 12; x++)
            {
                mesh.Vertices.Add([shortEdge && x == 1 ? .000001 : x, y, 3]);
                uvs.Add([x / 12d, y / 12d]);
                if (x > 0 && y > 0)
                {
                    var index = y * 13 + x;
                    mesh.Faces.Add([index - 14, index - 13, index]);
                    mesh.Faces.Add([index - 14, index, index - 1]);
                }
            }
        }

        using var image = new SKBitmap(128, 64);
        image.Erase(SKColors.Green);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        var path = Path.Combine(folder, "grid.glb");
        writer.Write(path, mesh, uvs, jpeg.ToArray());
        return path;
    }

    private void Reduce()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "small.glb");
            var results = remesher.Run(Grid(directory.FullName), path, [new("test", 150, 32)], false, 90, default);
            var model = reader.Read(path, default);
            Check(model.Mesh.Faces.Count < 288 && model.Mesh.Faces.Count == results.Single().Triangles, "Incorrect face count.");
            Check(model.Mesh.Vertices.All(point => point[2] == 3), "Changed coordinate frame.");
            Check(model.Mesh.Vertices.Count(point => point[0] is 0 or 12 || point[1] is 0 or 12) == 48, "Lost boundary.");
            using var texture = SKBitmap.Decode(model.Atlas);
            Check(texture.Width == 32 && texture.Height == 16, "Unexpected atlas dimensions.");
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private void Rebake()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var source = Path.Combine(directory.FullName, "islands.glb");
            var mesh = new Surface();
            var uvs = new List<double[]>();
            for (var y = 0; y < 12; y++)
            {
                for (var x = 0; x < 12; x++)
                {
                    var start = mesh.Vertices.Count;
                    var u = x < 6 ? .05 : .55;
                    mesh.Vertices.Add([x, y, 3]);
                    mesh.Vertices.Add([x + 1, y, 3]);
                    mesh.Vertices.Add([x + 1, y + 1, 3]);
                    mesh.Vertices.Add([x, y + 1, 3]);
                    uvs.Add([u, .1]);
                    uvs.Add([u + .4, .1]);
                    uvs.Add([u + .4, .9]);
                    uvs.Add([u, .9]);
                    mesh.Faces.Add([start, start + 1, start + 2]);
                    mesh.Faces.Add([start, start + 2, start + 3]);
                }
            }

            using var texture = new SKBitmap(128, 128);
            texture.Erase(SKColors.Red);
            texture.Erase(SKColors.Blue, new SKRectI(64, 0, 128, 128));
            using var jpeg = texture.Encode(SKEncodedImageFormat.Jpeg, 100);
            writer.Write(source, mesh, uvs, jpeg.ToArray());
            var path = Path.Combine(directory.FullName, "baked.glb");
            var levels = new RemeshLevel[] { new("test", 100, 128) };
            var original = remesher.Run(source, path + ".original", levels, false, 95, default);
            Check(original.Single().Triangles == 288, "The fixture should be locked by its seams.");
            remesher.Run(source, path, levels, false, 95, default, rebake: true);
            var baked = reader.Read(path, default);
            Check(baked.Mesh.Faces.Count is > 0 and <= 100, "Rebake did not reach the geometry budget.");
            using var atlas = SKBitmap.Decode(baked.Atlas);
            Check(atlas.Width == 128 && atlas.Height == 128, "Unexpected atlas size.");
            var red = 0;
            var blue = 0;
            foreach (var face in baked.Mesh.Faces)
            {
                var position = face.Average(i => baked.Mesh.Vertices[i][0]);
                var x = face.Average(i => baked.Uvs[i][0]) * atlas.Width;
                var y = face.Average(i => baked.Uvs[i][1]) * atlas.Height;
                var colour = atlas.GetPixel((int)x, (int)y);
                if (position < 5)
                {
                    Check(colour.Red > 150 && colour.Blue < 100, "Lost red surface colour.");
                    red++;
                }
                else if (position > 7)
                {
                    Check(colour.Blue > 150 && colour.Red < 100, "Lost blue surface colour.");
                    blue++;
                }
            }

            Check(red > 0 && blue > 0, "Missing samples on one side.");
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private void Protection()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var source = Path.Combine(directory.FullName, "bad.glb");
            File.WriteAllText(source, "invalid");
            var output = Path.Combine(directory.FullName, "out.glb");
            RemeshLevel[] levels = [new("test", 150, 32)];
            Expect<EchoException>(() => remesher.Run(source, output, levels, false, 90, default));
            Expect<EchoException>(() => remesher.Run(source, source, levels, false, 90, default));
            Check(!Path.Exists(output) && File.ReadAllText(source) == "invalid", "Unexpected files.");
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private void CompressionGuard()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "regular.glb");
            RemeshLevel[] levels = [new("preview", 500, 128, 18)];
            var original = Grid(directory.FullName);
            var result = remesher.Run(original, path, levels, true, 90, default).Single();
            Check(result.PositionBits == 18, "Expected the smaller candidate for a regular surface.");
            Check(reader.Read(path, default).Mesh.Faces.Count == 288, "Triangle count changed.");

            var tiny = directory.CreateSubdirectory("tiny");
            var fallback = Path.Combine(tiny.FullName, "fallback.glb");
            var source = Grid(tiny.FullName, shortEdge: true);
            var guarded = remesher.Run(source, fallback, levels, true, 90, default).Single();
            Check(guarded.PositionBits == 0, "Expected full precision to avoid a collapsed edge.");
            var model = reader.Read(fallback, default);
            Check(model.Mesh.Faces.Count == 288, "Fallback lost faces.");
            Check(model.Mesh.Vertices.Any(v => v[0] is > 0 and < .000002), "Lost the short edge.");
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private void RoundTrip()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var output = Path.Combine(directory.FullName, "levels");
            RemeshLevel[] levels = [new("near", 500, 256), new("far", 160, 32)];
            var results = remesher.Run(Grid(directory.FullName), output, levels, true, 90, default);
            Check(results.Count == 2, "Missing output level.");
            foreach (var result in results)
            {
                var model = reader.Read(Path.Combine(output, result.Uri), default);
                Check(model.Mesh.Faces.Count == result.Triangles, "Draco changed face count.");
                Check(model.Uvs.Count == model.Mesh.Vertices.Count, "Missing texture coordinates.");
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
