using System.Text.Json;
using Echo.Imaging;
using Echo.Tiling;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline;
using Echo.Pipeline.Runs;
using Echo.Projects;
using SkiaSharp;

namespace Echo.Tests;

public sealed class LodProcessingTests
{
    private readonly IProjectStoreFactory stores;
    private readonly IRunContextFactory contexts;
    private readonly IFileOperations files;
    private readonly ITileBuilder tiles;
    private readonly IJsonCodec json;
    private readonly IRasterImageService images;
    private readonly IPipelineStage texture;
    private readonly IPipelineStage export;

    public LodProcessingTests(IProjectStoreFactory stores, IRunContextFactory contexts, IFileOperations files,
        IRasterImageService images, IEnumerable<IPipelineStage> stages, ITileBuilder tiles, IJsonCodec json)
    {
        this.stores = stores;
        this.contexts = contexts;
        this.files = files;
        this.tiles = tiles;
        this.json = json;
        this.images = images;
        texture = stages.Single(stage => stage.Name == "texture");
        export = stages.Single(stage => stage.Name == "export");
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("LOD settings preserve legacy snapshots and round-trip enabled and disabled configurations", Snapshot);
        tests.Run("LOD levels share scene-wide budgets across subdivisions and mixed viewer cuts", Budgets);
        tests.Run("LOD processing textures saved tile geometry and packages native tiles", Pipeline);
    }

    private void Snapshot()
    {
        var legacy = JsonSerializer.Deserialize<Settings>("{\"exportLod\":true,\"exportLodDepth\":3,\"exportLodTextureSize\":4096}", json.Options)!;
        Check(legacy.ProcessingKind == ProcessingKind.Lod && legacy.LodDepth == 3 && legacy.LodTextureSize == 4096,
            "Legacy JSON settings must migrate.");
        var canonical = JsonSerializer.Deserialize<Settings>("{\"processingKind\":\"model\",\"exportLod\":true,\"lodDepth\":2,\"exportLodDepth\":4}", json.Options)!;
        Check(canonical.ProcessingKind == ProcessingKind.Model && canonical.LodDepth == 2, "Canonical settings must win.");
        Check(!json.Encode(legacy).Contains("exportLod"), "New JSON must use processing settings only.");
        var path = Path.GetTempFileName();
        var codec = new ProjectSnapshotCodec();
        try
        {
            foreach (var settings in new[]
            {
                new Settings(),
                new Settings { ProcessingKind = ProcessingKind.Lod, LodDepth = 3, LodTextureSize = 4096 },
                new Settings { ProcessingKind = ProcessingKind.Model, LodDepth = 4, LodTextureSize = 1024 },
                new Settings { ProcessingKind = ProcessingKind.Lod, FaceLimit = 1000, LodTriangleBudgets = [100, 400, 1000] }
            })
            {
                using (var stream = File.Create(path))
                {
                    codec.Write(stream, new ProjectData { Settings = settings });
                }

                var restored = codec.Read(path).Settings;
                Check(restored.ProcessingKind == settings.ProcessingKind && restored.LodDepth == settings.LodDepth
                    && restored.LodTextureSize == settings.LodTextureSize, "Snapshot lost LOD settings.");
                Check((restored.LodTriangleBudgets ?? []).SequenceEqual(settings.LodTriangleBudgets ?? []), "Snapshot lost level budgets.");
                var expectedMagic = settings.LodTriangleBudgets != null ? "EPR5" : settings.LodDepth == 2 ? "EPR1" : "EPR4";
                Check(System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(path), 0, 4) == expectedMagic,
                    "Default snapshots must retain their legacy format.");
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private void Budgets()
    {
        Check(LodTriangleBudgets.Resolve(2, 2000000).SequenceEqual(new[] { 125000, 500000, 2000000 }),
            "Default budgets must describe whole levels");
        var source = Grid(32);
        foreach (var budgets in new[] { new[] { 256, 1024 }, new[] { 256, 512, 1024 } })
        {
            var root = tiles.Build(source, budgets, (_, _) => { }, default);
            var frontier = new[] { root };
            for (var level = 0; level < budgets.Length; level++)
            {
                Check(frontier.Sum(tile => tile.Triangles) <= budgets[level], "A level exceeded its scene-wide budget");
                Check(frontier.Sum(tile => tile.TriangleBudget!.Value) <= budgets[level], "Allocations multiply the level budget");
                Check(frontier.All(tile => tile.Triangles <= tile.TriangleBudget), "A tile exceeded its allocation");
                frontier = frontier.SelectMany(tile => tile.Children).ToArray();
            }

            Check(MaximumCut(root) <= budgets[^1], "Mixed automatic LOD selection can exceed the finest scene budget");
        }

        try
        {
            tiles.Build(Grid(4), [1, 32], (_, _) => { }, default);
            throw new InvalidOperationException("Impossible boundary-preserving budget was silently exceeded");
        }
        catch (EchoException error)
        {
            Check(error.Message.Contains("budget", StringComparison.OrdinalIgnoreCase), "Budget failure needs an actionable explanation");
        }

        foreach (var invalid in new[] { new[] { 100, 50, 1000 }, new[] { 100, 400, 1001 }, new[] { 0, 400, 1000 } })
        {
            try
            {
                new Settings { ProcessingKind = ProcessingKind.Lod, FaceLimit = 1000, LodTriangleBudgets = invalid.ToList() }.Validate();
                throw new InvalidOperationException("Invalid level budgets were accepted");
            }
            catch (EchoException)
            {
            }
        }
    }

    private int MaximumCut(TileNode tile)
    {
        return Math.Max(tile.Triangles, tile.Children.Sum(MaximumCut));
    }

    private Surface Grid(int divisions)
    {
        var mesh = new Surface();
        for (var y = 0; y <= divisions; y++)
        {
            for (var x = 0; x <= divisions; x++)
            {
                mesh.Vertices.Add([x, y, 0]);
            }
        }

        for (var y = 0; y < divisions; y++)
        {
            for (var x = 0; x < divisions; x++)
            {
                var corner = y * (divisions + 1) + x;
                mesh.Faces.Add([corner, corner + 1, corner + divisions + 2]);
                mesh.Faces.Add([corner, corner + divisions + 2, corner + divisions + 1]);
            }
        }

        return mesh;
    }

    private void Pipeline()
    {
        var directory = Path.Combine(Path.GetTempPath(), "echo-lod-pipeline-" + Guid.NewGuid().ToString("N"));
        var store = stores.Open(Path.Combine(directory, "scan.echo"));
        store.Init("LOD integration");
        try
        {
            using var photo = new SKBitmap(128, 128);
            photo.Erase(new SKColor(180, 110, 55));
            images.Save(photo, store.PathFor("source.png"), SKEncodedImageFormat.Png);
            store.Edit(project =>
            {
                project.Images = [new Photo { Id = "a", Name = "a.png", Source = "source.png", Width = 128, Height = 128, FocalPixels = 64 }];
                project.Settings.ComputeBackend = ComputeBackend.Cpu;
                project.Settings.OptimiseVegetation = false;
                project.Settings.TextureSuppressSky = false;
                project.Settings.TextureSize = 256;
                project.Settings.LodTextureSize = 1024;
            });
            files.AtomicData(store.PathFor("artifacts/alignment/test/scene.json"), new ReconstructionScene
            {
                Cameras = [new CameraPose { ImageId = "a" }]
            });
            var surface = new Surface();
            for (var y = 0; y <= 16; y++)
            {
                for (var x = 0; x <= 16; x++)
                {
                    surface.Vertices.Add([(x - 8) / 8d, (y - 8) / 8d, 10]);
                }
            }

            for (var y = 0; y < 16; y++)
            {
                for (var x = 0; x < 16; x++)
                {
                    var corner = y * 17 + x;
                    surface.Faces.Add([corner, corner + 1, corner + 18]);
                    surface.Faces.Add([corner, corner + 18, corner + 17]);
                    surface.SourceImages.Add("a");
                    surface.SourceImages.Add("a");
                }
            }

            files.AtomicData(store.PathFor("artifacts/mesh/test/mesh.json"), surface);
            files.AtomicJson(store.PathFor("artifacts/mesh/test/mesh.report.json"), new
            {
            });
            var standard = Bake(store);
            Check(!Directory.Exists(store.PathFor(standard.Artifacts["export"] + "/lod")), "LOD must be opt-in.");
            store.Edit(project => project.Settings.ProcessingKind = ProcessingKind.Lod);
            var geometries = new Dictionary<string, Surface>();
            var tileRoot = tiles.Build(surface, [128, 256, 512], (id, geometry) =>
            {
                geometries.Add(id, geometry);
                geometry.SourceImages = Enumerable.Repeat("a", geometry.Faces.Count).ToList();
                files.AtomicData(store.PathFor("artifacts/mesh/test/tiles/" + id + "/mesh.json"), geometry);
            }, default);
            Check(tileRoot.Children.Sum(child => child.Triangles) > tileRoot.Triangles,
                "Leaf tiles must retain detail beyond the overview triangle budget.");
            var bounds = TileGeometry.Bounds(surface);
            var region = new TileRegion(bounds[0][0], bounds[0][1], bounds[1][0], bounds[1][1]);
            foreach (var child in tileRoot.Children)
            {
                var quadrant = int.Parse(child.Id.AsSpan(5));
                var patch = TileGeometry.Extract(surface, Enumerable.Range(0, surface.Faces.Count)
                    .Where(face => TileGeometry.Quadrant(surface, face, region) == quadrant));
                var locked = TileGeometry.BoundaryVertices(patch);
                for (var vertex = 0; vertex < locked.Length; vertex++)
                {
                    if (locked[vertex])
                    {
                        Check(geometries[child.Id].Vertices.Any(point => point.SequenceEqual(patch.Vertices[vertex])),
                            "Tile simplification must preserve cut boundaries.");
                    }
                }
            }

            files.AtomicJson(store.PathFor("artifacts/mesh/test/tiles.json"), new TileManifest(1, "Test", "Y", "test", tileRoot));
            var tiled = Bake(store);
            Check(tiled.Artifacts["texture"] != standard.Artifacts["texture"], "LOD must bake each tile separately.");
            Check(tiled.Artifacts["export"] != standard.Artifacts["export"], "Enabling LOD must change export.");
            var folder = store.PathFor(tiled.Artifacts["export"] + "/lod");
            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "guide-tiles.json")));
            var root = manifest.RootElement.GetProperty("root");
            Check(root.GetProperty("children").GetArrayLength() == 4, "Expected all four sectors.");
            Check(root.GetProperty("triangles").GetInt32() < surface.Faces.Count, "Overview must be simplified.");
            foreach (var tile in root.GetProperty("children").EnumerateArray())
            {
                Check(File.Exists(Path.Combine(folder, tile.GetProperty("uri").GetString()!)), "Missing tile GLB.");
                Check(tile.GetProperty("photographicTextureSize").GetInt32() == 1024, "Tile texture setting was ignored.");
            }

            Check(Bake(store).Artifacts["export"] == tiled.Artifacts["export"], "Unchanged LOD must reuse its checkpoint.");
            store.Edit(project => project.Settings.LodTextureSize = 2048);
            var depth = Bake(store);
            Check(depth.Artifacts["export"] != tiled.Artifacts["export"], "LOD resolution must invalidate export.");
            Check(depth.Artifacts["texture"] != tiled.Artifacts["texture"], "LOD resolution must invalidate texture.");
            store.Edit(project => project.Settings.ProcessingKind = ProcessingKind.Model);
            Check(Bake(store).Artifacts["export"] == standard.Artifacts["export"], "Disabling LOD must recover standard export.");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private RunData Bake(IProjectStore store)
    {
        var run = new RunData
        {
            Id = Guid.NewGuid().ToString("N"),
            Target = "export",
            Snapshot = store.Load(),
            Artifacts = new Dictionary<string, string>
            {
                ["alignment"] = "artifacts/alignment/test",
                ["mesh"] = "artifacts/mesh/test",
                ["cloud"] = "artifacts/cloud/test",
                ["fusion"] = "artifacts/fusion/test"
            }
        };
        using var context = contexts.Create(store, run, default, null);
        context.Start();
        texture.Execute(context);
        export.Execute(context);
        context.Complete();
        return run;
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
