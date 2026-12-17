using System.Text.Json;
using Echo.Cli;
using Echo.Cli.Commands.Processing;
using Echo.Imaging;
using Echo.Models;
using Echo.Projects;
using Echo.Texturing;
using Echo.Texturing.Layout;
using Echo.Texturing.Reuse;
using SkiaSharp;

namespace Echo.Tests;

public sealed class TextureIslandReuseTests
{
    private readonly ITextureBaker baker;
    private readonly IProjectStoreFactory stores;
    private readonly IRasterImageService images;
    private readonly IArgumentParser parser;
    private readonly ITextureLayoutPlanner planner;
    private readonly ITextureIslandReuser reuser;

    public TextureIslandReuseTests(ITextureBaker baker, IProjectStoreFactory stores, IRasterImageService images, IArgumentParser parser,
        ITextureLayoutPlanner planner, ITextureIslandReuser reuser)
    {
        this.baker = baker;
        this.stores = stores;
        this.images = images;
        this.parser = parser;
        this.planner = planner;
        this.reuser = reuser;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Atlas spans match Skia for both channel orders, padded rows and transparent texels", () =>
        {
            foreach (var type in new[] { SKColorType.Bgra8888, SKColorType.Rgba8888 })
            {
                foreach (var padding in new[] { 0, 12 })
                {
                    var info = new SKImageInfo(29, 17, type, SKAlphaType.Premul);
                    using var bitmap = new SKBitmap(info, info.RowBytes + padding);
                    bitmap.Pixels = Enumerable.Range(0, info.Width * info.Height)
                        .Select(i => new SKColor((byte)i, (byte)(i * 13), (byte)(i * 79), (byte)(i % 2 == 0 ? 255 : i % 255)))
                        .ToArray();
                    using var reader = new AtlasPixelReader(bitmap);
                    for (var y = 0; y < reader.Height; y++)
                    {
                        for (var x = 0; x < reader.Width; x++)
                        {
                            Check(reader.GetPixel(x, y) == bitmap.GetPixel(x, y), "Atlas pixel differs from Skia");
                        }
                    }
                }
            }
        });
        tests.Run("Photograph cache retains leased pixels and evicts within its byte budget", () =>
        {
            var root = Directory.CreateTempSubdirectory("echo-photo-cache-").FullName;
            try
            {
                using var image = new SKBitmap(16, 16);
                image.Erase(SKColors.Green);
                var first = Path.Combine(root, "first.png");
                var second = Path.Combine(root, "second.png");
                images.Save(image, first, SKEncodedImageFormat.Png);
                image.Erase(SKColors.Blue);
                images.Save(image, second, SKEncodedImageFormat.Png);
                using var cache = new TexturePhotographCache(1024);
                SKBitmap original;
                using (var lease = cache.Acquire(first))
                {
                    original = lease.Bitmap;
                    using var overflow = cache.Acquire(second);
                    Check(lease.Bitmap.GetPixel(0, 0) == SKColors.Green && overflow.Bitmap.GetPixel(0, 0) == SKColors.Blue,
                        "An active lease must survive another photograph's decode");
                }

                using (var hit = cache.Acquire(first))
                {
                    Check(ReferenceEquals(original, hit.Bitmap), "An unchanged photograph should be reused across passes");
                }

                using (var replacement = cache.Acquire(second))
                {
                    Check(replacement.Bitmap.GetPixel(0, 0) == SKColors.Blue, "Eviction changed source pixels");
                }

                using var reloaded = cache.Acquire(first);
                Check(!ReferenceEquals(original, reloaded.Bitmap) && reloaded.Bitmap.GetPixel(0, 0) == SKColors.Green,
                    "The byte budget must evict the earlier photograph without changing a reload");
            }
            finally
            {
                Directory.Delete(root, true);
            }
        });
        tests.Run("Island reuse defaults and tolerances survive JSON, binary snapshots and CLI overrides", Persistence);
        tests.Run("Uniform island matching checks every pixel and enforces colour and variation tolerances", Classification);
        tests.Run("Small texture patterns share rotated matches while retaining detail", Patterns);
        tests.Run("Shared islands increase real photographic resolution while preserving faces, colours and valid UVs", Bake);
    }

    private void Persistence()
    {
        var folder = Path.Combine(Path.GetTempPath(), "echo-reuse-settings-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = stores.Open(folder);
            store.Init("Reuse");
            Check(!store.Load().Settings.TextureReuseIslands, "Balanced disables island reuse");
            store.Edit(project =>
            {
                project.Settings.SemanticMode = SemanticMode.Lightweight;
                project.Settings.SemanticResolutionDivisor = 0;
                project.Settings.TextureReuseIslands = true;
            });
            var legacy = store.Load();
            Check(legacy.Settings.TextureReuseIslands && legacy.Settings.TextureReuseColourTolerance == 3
                && legacy.Settings.TextureReuseVariationTolerance == 6, "Old snapshots adopt conservative enabled defaults");
            store.Edit(project =>
            {
                project.Settings.TextureReuseIslands = false;
                project.Settings.TextureReuseColourTolerance = 8;
                project.Settings.TextureReuseVariationTolerance = 12;
                project.Settings.LodTriangleBudgets = [100, 400, 1600];
                project.Settings.TextureCorrectLensFlare = true;
            });
            var saved = store.Load().Settings;
            Check(!saved.TextureReuseIslands && saved.TextureReuseColourTolerance == 8 && saved.TextureReuseVariationTolerance == 12,
                "All reuse settings survive binary snapshots");
            Check(saved.TextureCorrectLensFlare && saved.LodTriangleBudgets!.SequenceEqual([100, 400, 1600]), "Other versioned settings survive");
            var json = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(saved))!;
            Check(!json.TextureReuseIslands && json.TextureReuseColourTolerance == 8, "JSON retains opt-out and tolerance");
            Check(JsonSerializer.Deserialize<Settings>("{}")!.TextureReuseIslands, "Older JSON defaults on");
            var options = TextureRunOptionParser.Parse(parser.Parse(["run", "start", "--reuse-islands", "on",
                "--reuse-colour-tolerance", "2", "--reuse-variation-tolerance", "5"]))!;
            options.Apply(saved);
            Check(saved.TextureReuseIslands && saved.TextureReuseColourTolerance == 2 && saved.TextureReuseVariationTolerance == 5,
                "CLI options apply independently");
            TextureRunOptionParser.Parse(parser.Parse(["run", "start", "--reuse-islands", "off"]))!.Apply(saved);
            Check(!saved.TextureReuseIslands, "CLI supports explicit opt-out");
            foreach (var value in new[] { "-1", "33", "NaN", "2.5" })
            {
                Expect<EchoException>(() => TextureRunOptionParser.Parse(parser.Parse(["run", "start", "--reuse-colour-tolerance", value])));
            }

            saved.TextureReuseVariationTolerance = 65;
            Expect<EchoException>(saved.Validate);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private void Classification()
    {
        using var atlas = new SKBitmap(16, 16);
        atlas.Erase(new SKColor(100, 120, 80));
        var patch = new TexturePatch { Bounds = new SKRect(0, 0, 12, 12), AtlasBounds = new SKRect(2, 2, 14, 14) };
        patch.Coordinates.Add(0, [0, 0]);
        patch.Coordinates.Add(1, [12, 0]);
        patch.Coordinates.Add(2, [12, 12]);
        patch.Coordinates.Add(3, [0, 12]);
        patch.Triangles.Add([0, 1, 2]);
        patch.Triangles.Add([0, 2, 3]);
        var uniform = TextureIslandClassifier.Measure(atlas, patch, 1, 6, default)!;
        Check(TextureIslandClassifier.Matches(uniform, new SKColor(103, 120, 80), 3, 6), "Inclusive match tolerance");
        Check(!TextureIslandClassifier.Matches(uniform, new SKColor(104, 120, 80), 3, 6), "Different colour cannot share");
        atlas.SetPixel(11, 7, new SKColor(107, 120, 80));
        Check(TextureIslandClassifier.Measure(atlas, patch, 1, 6, default) == null, "A single narrow detail rejects the entire island");
        Check(TextureIslandClassifier.Measure(atlas, patch, 1, 7, default) != null, "Variation tolerance is configurable");
        atlas.Erase(new SKColor(100, 120, 80));
        atlas.SetPixel(1, 5, SKColors.White);
        Check(TextureIslandClassifier.Measure(atlas, patch, 1, 6, default) == null, "Filtering margins are checked too");
        atlas.Erase(new SKColor(100, 120, 80));
        Check(TextureIslandClassifier.Measure(atlas, patch, 0.05, 6, default) != null, "Uniform subpixel islands can share a swatch");
        patch.Triangles.RemoveAt(1);
        atlas.SetPixel(3, 12, SKColors.White);
        Check(TextureIslandClassifier.Measure(atlas, patch, 1, 6, default) != null, "Unrelated colours outside the triangle footprint do not reject an island");
        Expect<OperationCanceledException>(() => TextureIslandClassifier.Measure(atlas, patch, 1, 6, new CancellationToken(true)));
    }

    private void Patterns()
    {
        using var atlas = new SKBitmap(32, 32);
        atlas.Erase(SKColors.Black);
        for (var y = 0; y < 12; y++)
        {
            for (var x = 0; x < 12; x++)
            {
                atlas.SetPixel(x, y, new SKColor((byte)(40 + 6 * x), (byte)(80 + 4 * y), 110));
                atlas.SetPixel(x + 16, y, new SKColor((byte)(40 + 6 * (11 - y)), (byte)(80 + 4 * x), 110));
                var contrast = (x + y) % 2 == 0 ? 20 : -20;
                atlas.SetPixel(x, y + 16, new SKColor((byte)(73 + contrast), (byte)(102 + contrast), 110));
            }
        }

        var first = TexturePatternCapture.Capture(atlas, new TexturePatch { AtlasBounds = new SKRect(2, 2, 10, 10) });
        var rotated = TexturePatternCapture.Capture(atlas, new TexturePatch { AtlasBounds = new SKRect(18, 2, 26, 10) });
        var different = TexturePatternCapture.Capture(atlas, new TexturePatch { AtlasBounds = new SKRect(2, 18, 10, 26) });
        var groups = TexturePatternMatcher.Group([
            new TexturePatternCandidate(0, first), new TexturePatternCandidate(1, rotated), new TexturePatternCandidate(2, different)
        ], new Settings { TextureReuseColourTolerance = 1, TextureReuseVariationTolerance = 1 }, default);
        Check(groups.Count == 1 && groups[0].Islands.SequenceEqual([0, 1]), "Only matching texture patterns share, even with similar average colours");
        Check(groups[0].Rotations[1] == 1, "A quarter-turn match records its UV transform");
        var pixels = new SKColor[32 * 32];
        TextureSharedSwatches.Paint(pixels, 32, [new TextureSharedSwatch(new SKRect(4, 4, 20, 20), first.Mean, first, 1)]);
        Check(pixels[12 * 32 + 8] == first.Sample(8.5 / 16, 1 - 4.5 / 16), "Packed pattern rotation is inverted when painting");
        Check(pixels[5 * 32 + 5] != pixels[18 * 32 + 18], "A shared texture pattern retains its gradient instead of becoming a flat colour");
    }

    private void Bake()
    {
        var folder = Path.Combine(Path.GetTempPath(), "echo-reuse-bake-" + Guid.NewGuid().ToString("N"));
        var store = stores.Open(folder);
        store.Init("Reuse baking");
        try
        {
            var green = new SKColor(70, 120, 80);
            using var solid = new SKBitmap(128, 128);
            solid.Erase(green);
            images.Save(solid, store.PathFor("solid.png"), SKEncodedImageFormat.Png);
            using var detail = new SKBitmap(128, 128);
            for (var y = 0; y < 128; y++)
            {
                for (var x = 0; x < 128; x++)
                {
                    detail.SetPixel(x, y, (x / 3 + y / 3) % 2 == 0 ? SKColors.SandyBrown : SKColors.DarkSlateGray);
                }
            }

            images.Save(detail, store.PathFor("detail.png"), SKEncodedImageFormat.Png);
            var project = new ProjectData
            {
                Images = [new Photo { Id = "solid", Source = "solid.png", Width = 128, Height = 128, FocalPixels = 64 },
                    new Photo { Id = "detail", Source = "detail.png", Width = 128, Height = 128, FocalPixels = 64 }],
                Settings = new Settings
                {
                    ComputeBackend = ComputeBackend.Cpu,
                    TextureSize = 256,
                    TextureReuseIslands = false,
                    TextureColourEnhancement = 0,
                    TextureSeamBlendPixels = 0,
                    TextureSuppressSky = false,
                    TextureJpegQuality = 100
                }
            };
            var scene = new ReconstructionScene { Cameras = [new CameraPose { ImageId = "solid" }, new CameraPose { ImageId = "detail" }] };
            var mesh = Mesh();
            var baseline = baker.Bake(store, project, scene, mesh, store.PathFor("before.jpg"), default);
            project.Settings.TextureReuseIslands = true;
            var layout = planner.Plan(project, scene, mesh, default);
            using var originalAtlas = SKBitmap.Decode(store.PathFor("before.jpg"));
            var originalUvs = baseline.Uvs.Select(uv => uv.ToArray()).ToArray();
            var originalDensity = baseline.TexelsPerWorldUnit;
            baseline.TexelsPerWorldUnit = 1e6;
            Check(!reuser.Apply(project.Settings, layout, baseline, originalAtlas, default), "A worse packing proposal is rejected");
            Check(baseline.Uvs.Zip(originalUvs).All(pair => pair.First.SequenceEqual(pair.Second)) && baseline.SharedFaces.Length == 0,
                "Rejected packing leaves the original UVs and ownership intact");
            baseline.TexelsPerWorldUnit = originalDensity;
            project.Settings.TextureCorrectLensFlare = true;
            Check(!reuser.Apply(project.Settings, layout, baseline, originalAtlas, default), "Photographic correction retains unique islands");
            project.Settings.TextureCorrectLensFlare = false;
            Expect<OperationCanceledException>(() => reuser.Apply(project.Settings, layout, baseline, originalAtlas, new CancellationToken(true)));
            var shared = baker.Bake(store, project, scene, mesh, store.PathFor("after.jpg"), default);
            Check(baseline.ReusedIslandCount == 0 && shared.ReusedIslandCount == 8 && shared.SharedSwatchCount == 1,
                "Eight matching uniform islands share exactly one colour patch");
            Check(shared.TexelsPerWorldUnit > baseline.TexelsPerWorldUnit * 2, "Released space buys genuine rebaked detail");
            Check(shared.Surface!.Faces.Count == mesh.Faces.Count && shared.Surface.SourceImages.SequenceEqual(baseline.Surface!.SourceImages),
                "Every face and photograph assignment survives");
            Check(shared.Surface.Vertices.Zip(baseline.Surface!.Vertices).All(pair => pair.First.SequenceEqual(pair.Second)), "Geometry is unchanged");
            using var atlas = SKBitmap.Decode(store.PathFor("after.jpg"));
            for (var index = 0; index < shared.Surface.Faces.Count; index++)
            {
                var face = shared.Surface.Faces[index];
                var a = shared.Uvs[face[0]];
                var b = shared.Uvs[face[1]];
                var c = shared.Uvs[face[2]];
                var area = Math.Abs((b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]));
                Check(area > 1e-12, "Reused UV triangles do not collapse");
                Check(face.All(vertex => shared.Uvs[vertex].All(value => value > 0 && value < 1)), "All UVs stay inside the atlas");
                if (shared.IsSharedFace(index))
                {
                    var colour = atlas.GetPixel((int)((a[0] + b[0] + c[0]) / 3 * 256), (int)((a[1] + b[1] + c[1]) / 3 * 256));
                    Check(Math.Abs(colour.Red - green.Red) < 5 && Math.Abs(colour.Green - green.Green) < 5
                        && Math.Abs(colour.Blue - green.Blue) < 5, "Shared colour survives baking, padding and JPEG encoding");
                }
                else
                {
                    Check(shared.Surface.SourceImages[index] == "detail", "Detailed photographs remain unique");
                }
            }

            project.Settings.TexturePriority = new TexturePriorityPainting
            {
                AlignmentArtifact = "a",
                Strokes = [new TexturePriorityStroke { Weight = 4, Samples = [new TextureBrushSample { Centre = [0, 0, 10], Radius = 20, Depth = 1 }] }]
            };
            var protectedTexture = baker.Bake(store, project, scene, mesh, store.PathFor("protected.jpg"), default);
            Check(protectedTexture.ReusedIslandCount == 0, "Painted high-priority islands stay unique");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private Surface Mesh()
    {
        var mesh = new Surface();
        for (var index = 0; index < 9; index++)
        {
            var x = index % 3 * 2 - 3;
            var y = index / 3 * 2 - 3;
            var start = mesh.Vertices.Count;
            mesh.Vertices.Add([x, y, 10]);
            mesh.Vertices.Add([x + 1, y, 10]);
            mesh.Vertices.Add([x + 1, y + 1, 10]);
            mesh.Vertices.Add([x, y + 1, 10]);
            mesh.Faces.Add([start, start + 1, start + 2]);
            mesh.Faces.Add([start, start + 2, start + 3]);
            mesh.SourceImages.Add(index == 8 ? "detail" : "solid");
            mesh.SourceImages.Add(index == 8 ? "detail" : "solid");
        }

        return mesh;
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception(message);
        }
    }

    private void Expect<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }

        throw new Exception($"Expected {typeof(T).Name}.");
    }
}
