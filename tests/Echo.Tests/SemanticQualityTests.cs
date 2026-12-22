using Echo.Depth;
using Echo.Geometry;
using Echo.Imaging;
using Echo.Meshing.Visibility;
using Echo.Meshing.Volumes;
using Echo.Meshing;
using Echo.Models;
using Echo.Pipeline.Semantics;
using Echo.Projects;
using Echo.SceneSemantics;
using Echo.Simplification;
using Echo.Storage.Artifacts;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Texturing.Layout;
using Echo.Texturing;
using SkiaSharp;

namespace Echo.Tests;

public sealed class SemanticQualityTests
{
    private readonly IEdgeCollapse simplifier;
    private readonly ITexturePatchBuilder charts;
    private readonly ITextureLayoutPlanner layouts;
    private readonly ICliffDepthRecovery recovery;
    private readonly IProjectStoreFactory stores;
    private readonly IRasterImageService images;
    private readonly ICloudSemanticGridStore cloudGrids;

    public SemanticQualityTests(IEdgeCollapse simplifier, ICliffDepthRecovery recovery, IProjectStoreFactory stores, IRasterImageService images, ITexturePatchBuilder charts, ITextureLayoutPlanner layouts, ICloudSemanticGridStore cloudGrids)
    {
        this.cloudGrids = cloudGrids;
        this.simplifier = simplifier;
        this.charts = charts;
        this.layouts = layouts;
        this.recovery = recovery;
        this.stores = stores;
        this.images = images;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Object masks separate people, vehicles and uncertain pixels without changing standard semantics", () =>
        {
            const int pixels = 8;
            var logits = new float[150 * pixels];
            var classes = new[] { 12, 20, 80, 83, 102, 127, 2 };
            for (var i = 0; i < classes.Length; i++)
            {
                logits[classes[i] * pixels + i] = 20;
            }

            var mask = SceneObjectClassification.Decode(pixels, 1, logits);
            Check(mask.Labels.SequenceEqual(new byte[] { 1, 2, 2, 2, 2, 2, 0, 0 }), "Object classes");
            var photo = new Photo { Id = "a", Width = 800, Height = 100 };
            var points = Enumerable.Range(0, 5).Select(i => new CloudPoint
            {
                ImageB = "a",
                PixelB = [120 + 100 * i, 40],
                Position = [i, 1, 2]
            }).ToList();
            var box = ObjectMaskProjection.Suggest(photo, mask, points).Single();
            Check(box.Mode == CropRegionMode.Exclude && box.CentreX == 2, "Vehicle support");
            Check(ObjectMaskProjection.Suggest(photo, mask, Enumerable.Repeat(points[0], 10)).Count == 0, "Repeated track");
        });

        tests.Run("Blocked semantic decoding preserves scalar probabilities across block tails", () =>
        {
            const int pixels = 513;
            var random = new Random(734);
            var logits = Enumerable.Range(0, 150 * pixels).Select(_ => (float)(random.NextDouble() * 12 - 6)).ToArray();
            var map = SemanticProbabilities.Decode("image", pixels, 1, logits);
            for (var pixel = 0; pixel < pixels; pixel++)
            {
                var maximum = Enumerable.Range(0, 150).Max(label => logits[label * pixels + pixel]);
                double total = 0;
                double vegetation = 0;
                double rock = 0;
                for (var label = 0; label < 150; label++)
                {
                    var probability = Math.Exp(logits[label * pixels + pixel] - maximum);
                    total += probability;
                    if (label is 4 or 9 or 17 or 29 or 66 or 72)
                    {
                        vegetation += probability;
                    }

                    if (label is 16 or 34)
                    {
                        rock += probability;
                    }
                }

                Check(map.Vegetation[pixel] == (byte)Math.Round(255 * vegetation / total), "Vegetation rounding changed");
                Check(map.Rock[pixel] == (byte)Math.Round(255 * rock / total), "Rock rounding changed");
                Check(map.Sky[pixel] == (byte)Math.Round(255 * Math.Exp(logits[2 * pixels + pixel] - maximum) / total), "Sky rounding changed");
            }
        });
        tests.Run("Semantic probabilities separate vegetation, rock and sky and preserve uncertain boundaries", () =>
        {
            var logits = Enumerable.Repeat(-20f, 150 * 4).ToArray();
            logits[4 * 4] = 20;
            logits[34 * 4 + 1] = 20;
            logits[2 * 4 + 2] = 20;
            logits[9 * 4 + 3] = 20;
            var map = SemanticProbabilities.Decode("image", 2, 2, logits);
            Check(map.Vegetation.SequenceEqual(new byte[] { 255, 0, 0, 255 }), "ADE20K vegetation labels");
            Check(map.Rock.SequenceEqual(new byte[] { 0, 255, 0, 0 }), "Rock excludes sky");
            Check(map.Sky.SequenceEqual(new byte[] { 0, 0, 255, 0 }), "Sky probabilities are retained separately");
            Check(SemanticProbabilities.ConservativeSample(map, map.Vegetation, .5, .5) == 0, "Mixed boundary stays full detail");
            Check(SemanticProbabilities.ConservativeSample(map, map.Vegetation, -1, .5) == 0, "Outside evidence is unknown");
        });
        tests.Run("Semantic tiles keep the photograph aspect ratio and cover every edge", () =>
        {
            var size = SemanticTileLayout.Resolve(6000, 4000);
            Check(size.Width == 1280 && size.Height == 852, "A 3:2 photograph keeps its aspect ratio");
            var columns = SemanticTileLayout.Origins(size.Width);
            var rows = SemanticTileLayout.Origins(size.Height);
            Check(columns.SequenceEqual(new[] { 0, 448, 768 }), "Columns overlap and end at the right edge");
            Check(rows.SequenceEqual(new[] { 0, 340 }), "Rows overlap and end at the bottom edge");
            var panorama = SemanticTileLayout.Resolve(8000, 1000);
            Check(panorama.Height == 512 && panorama.Width % SemanticTileConstants.Alignment == 0, "Narrow photographs still fit a whole tile");
            Check(SemanticTileLayout.Origins(512).SequenceEqual(new[] { 0 }), "A single tile covers a tile-sized edge");
        });
        tests.Run("Semantic segmentation follows the photograph ratio", () =>
        {
            var half = SemanticTileLayout.Resolve(4032, 3024, 2);
            Check(half.Width == 2016 && half.Height == 1512, "1:2 segments a 12 MP photograph at half size");
            var full = SemanticTileLayout.Resolve(4032, 3024, 1);
            Check(full.Width == 4032 && full.Height == 3024, "1:1 segments every photograph pixel");
            var quarter = SemanticTileLayout.Resolve(4032, 3024, 4);
            Check(quarter.Width == 1008 && quarter.Height == 756, "1:4 segments at quarter size");
            var legacy = SemanticTileLayout.Resolve(4032, 3024, 0);
            Check(legacy.Width == 1280 && legacy.Height == 960, "0 keeps the legacy fixed long edge");
            var small = SemanticTileLayout.Resolve(1600, 1200, 4);
            Check(small.Height == SemanticTileConstants.TileSize, "Small ratios still fit one whole tile");
            Expect<ArgumentOutOfRangeException>(() => SemanticTileLayout.Resolve(4032, 3024, -1));
            Check(new Settings().SemanticResolutionDivisor == 2, "New projects segment at half resolution");
            Expect<EchoException>(new Settings { SemanticResolutionDivisor = 3 }.Validate);

            Check(new Settings().SemanticMode == SemanticMode.OptimisedSky, "New projects use Optimised sky");
            Expect<EchoException>(new Settings { SemanticMode = (SemanticMode)255 }.Validate);
            var directory = Path.Combine(Path.GetTempPath(), "echo-semantic-ratio-" + Guid.NewGuid().ToString("N"));
            var store = stores.Open(directory);
            store.Init("Semantic ratio");
            try
            {
                foreach (var divisor in new[] { 0, 1, 2, 4 })
                {
                    foreach (var mode in Enum.GetValues<SemanticMode>())
                    {
                        store.Edit(project =>
                        {
                            project.Settings.SemanticResolutionDivisor = divisor;
                            project.Settings.SemanticMode = mode;
                        });

                        var saved = store.Load().Settings;
                        Check(saved.SemanticResolutionDivisor == divisor && saved.SemanticMode == mode, "Classification settings survive snapshot");
                    }
                }
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        });
        tests.Run("Adaptive semantic tiles preserve confident areas and refine material boundaries on demand", () =>
        {
            var planes = new SemanticProbabilityPlanes(32, 16);
            Check(!SemanticRefinement.NeedsTile(planes, 0, 0, 16, true), "Clear negative tile skips inference");
            planes.Rock[3] = 1;
            Check(!SemanticRefinement.NeedsTile(planes, 0, 0, 16, false), "Ignore unused rock context");
            Check(SemanticRefinement.NeedsTile(planes, 0, 0, 16, true), "Mixed rock tile");
            planes.Sky[3] = .5f;
            Check(SemanticRefinement.NeedsTile(planes, 0, 0, 16, false), "Uncertain sky");
            planes.Sky.AsSpan().Fill(1);
            Check(!SemanticRefinement.NeedsTile(planes, 16, 0, 16, false), "Uniform sky");
            planes.Sky[31] = 0;
            Check(SemanticRefinement.NeedsTile(planes, 16, 0, 16, false), "Hard boundary at right edge");
            var tiles = new SemanticTileAccumulator(32, 16);
            tiles.Add(new SemanticMap { Width = 16, Height = 16, Sky = new byte[256], Vegetation = new byte[256], Rock = new byte[256] }, 0, 0);
            tiles.ApplyRefinements(planes);
            Check(planes.Sky[0] == 0 && planes.Sky[15] == .875f && planes.Sky[16] == 1, "Only refine covered cells and feather edges");
        });

        tests.Run("Lightweight sky tiles cover the horizon once across overlapping rows", () =>
        {
            var planes = new SemanticProbabilityPlanes(504, 284);
            Check(SkyTileLayout.Plan(planes, 4, default).Count == 0, "Confident ground must skip inference");
            planes.Sky.AsSpan(0, 120 * planes.Width).Fill(1);
            var tiles = SkyTileLayout.Plan(planes, 4, default);
            Check(tiles.Count == 4, "A single horizon should not require two rows of five tiles");
            Check(tiles[0].Left == 0 && tiles[^1].Left + 512 == 2016, "Cover both ends of the horizon");
            var end = 0;
            foreach (var tile in tiles)
            {
                Check(tile.Top % 4 == 0 && tile.Left % 4 == 0, "Misaligned tile");
                Check(tile.Top <= 119 * 4 - 32 && tile.Top + 512 >= 121 * 4 + 32, "Keep both sides of the transition");
                Check(end == 0 || tile.Left <= end - 8, "Adjacent columns must overlap");
                end = tile.Left + 512;
            }

            planes.Sky.AsSpan().Fill(1);
            Check(SkyTileLayout.Plan(planes, 4, default).Count == 0, "Confident sky must skip inference");
            planes.Sky[^1] = .5f;
            Check(SkyTileLayout.Plan(planes, 4, default).SequenceEqual([new SemanticTileOrigin(1504, 624)]),
                "An isolated uncertain corner must still receive full resolution");
            Expect<OperationCanceledException>(() => SkyTileLayout.Plan(planes, 4, new CancellationToken(true)));
            Expect<ArgumentOutOfRangeException>(() => SkyTileLayout.Plan(planes, 3, default));
        });
        tests.Run("Sky refinement never increases the fixed grid budget or loses an uncertain cell", () =>
        {
            foreach (var cell in new[] { 1, 2, 4 })
            {
                var planes = new SemanticProbabilityPlanes(1024 / cell, 1652 / cell);
                var random = new Random(204);
                for (var sample = 0; sample < 16; sample++)
                {
                    var uncertain = Enumerable.Range(0, 2 * sample + 1).Select(_ => random.Next(planes.Sky.Length)).ToArray();
                    Array.Clear(planes.Sky);
                    foreach (var index in uncertain)
                    {
                        planes.Sky[index] = .5f;
                    }

                    var original = SemanticTileLayout.Origins(1024).Sum(left => SemanticTileLayout.Origins(1652).Count(top =>
                        SemanticRefinement.NeedsTile(planes, left / cell, top / cell, 512 / cell, false)));
                    var tiles = SkyTileLayout.Plan(planes, cell, default);
                    Check(tiles.Count <= original && tiles.Distinct().Count() == tiles.Count, "Unexpected extra tile");
                    foreach (var index in uncertain)
                    {
                        var x = index % planes.Width * cell;
                        var y = index / planes.Width * cell;
                        Check(tiles.Any(tile => (uint)(x - tile.Left) < 512 && (uint)(y - tile.Top) < 512), "Uncovered sky edge");
                    }
                }
            }
        });
        tests.Run("Only lightweight sky refinement invalidates the earlier tile cache", () =>
        {
            var settings = new Settings { SemanticMode = SemanticMode.Lightweight, DepthSuppressSky = true };
            Check(new SemanticInferencePlan(settings).CacheVersion == "echo-semantic-adaptive-sky-v2", "Stale sky result");
            settings.OptimiseVegetation = true;
            Check(new SemanticInferencePlan(settings).CacheVersion == "echo-semantic-adaptive-materials-v1", "Material cache changed");
            settings.SemanticMode = SemanticMode.Full;
            Check(new SemanticInferencePlan(settings).CacheVersion == "echo-semantic-upernet3-tiled-green", "Full map cache changed");
            settings.SemanticMode = SemanticMode.SinglePass;
            Check(new SemanticInferencePlan(settings).CacheVersion == "echo-semantic-single-512-v1", "Single pass cache changed");
        });
        tests.Run("Optimised sky uses a dedicated model and keeps legacy modes stable", () =>
        {
            var plan = new SemanticInferencePlan(new Settings());
            Check(plan.Model == SemanticModelKind.Sky && plan.UsesAlignment, "Use the aligned sky path");
            Check(plan.ResolutionDivisor == 2 && !plan.RefineMaterials, "Balanced must use half-resolution sky masking");
            Check((int)SemanticMode.Hybrid == 4 && (int)SemanticMode.OptimisedSky == 5, "Keep project and shared settings IDs stable");
            var existing = new SemanticInferencePlan(new Settings { SemanticMode = SemanticMode.Hybrid });
            Check(plan.CacheVersion != existing.CacheVersion, "Do not reuse tiled or experimental masks");
            var camera = new CameraPose { FocalPixels = 900 };
            var initial = plan.PhotoCacheVersion(camera);
            Check(initial != plan.PhotoCacheVersion(null), "A local scene has no known horizon");
            camera.Rotation = [1, 0, 0, 0, 0, 1, 0, -1, 0];
            Check(initial != plan.PhotoCacheVersion(camera), "Different elevations require new colour guidance");
            var rotated = plan.PhotoCacheVersion(camera);
            camera.FocalPixels = 1800;
            Check(rotated != plan.PhotoCacheVersion(camera), "Focal length changes the elevation of off-axis cells");
            Check(existing.PhotoCacheVersion(camera) == existing.CacheVersion, "Keep legacy image caches reusable");
        });
        tests.Run("Optimised sky falls back to Lightweight for each material consumer", () =>
        {
            var material = new SemanticInferencePlan(new Settings { SemanticMode = SemanticMode.Lightweight, OptimiseVegetation = true });
            foreach (var settings in new[]
            {
                new Settings { OptimiseVegetation = true },
                new Settings { RecoverCliffDepth = true },
                new Settings { ExcludeVegetationFromMatching = true }
            })
            {
                var plan = new SemanticInferencePlan(settings);
                Check(plan.Model == SemanticModelKind.Scene && !plan.UsesAlignment, "Material processing needs the scene model before alignment");
                Check(plan.AlgorithmVersion == material.AlgorithmVersion, "Use the existing Lightweight material cache");
            }
        });
        tests.Run("Hybrid sky guidance follows a colour edge without changing a confident region", () =>
        {
            var pixels = new SKColor[1024 * 512];
            var planes = new SemanticProbabilityPlanes(256, 128);
            for (var row = 0; row < 512; row++)
            {
                pixels.AsSpan(row * 1024, 256).Fill(SKColors.White);
            }

            for (var row = 0; row < planes.Height; row++)
            {
                planes.Sky.AsSpan(row * 256, 63).Fill(1);
                planes.Sky.AsSpan(row * 256 + 63, 2).Fill(.5f);
            }

            var tiles = HybridSkyRefinement.Plan(planes, pixels, 4, default);
            Check(planes.Sky[63] > .8f && planes.Sky[64] < .2f, "Keep the colour boundary sharp");
            Check(planes.Sky[62] == 1 && planes.Sky[65] == 0, "Keep the certain labels");
            Check(tiles.SequenceEqual([new SemanticTileOrigin(0, 0)]), "Retain the disputed edge on its original grid");
            Expect<OperationCanceledException>(() => HybridSkyRefinement.Plan(planes, pixels, 4, new CancellationToken(true)));
            Expect<ArgumentException>(() => HybridSkyRefinement.Plan(planes, [], 4, default));
        });
        tests.Run("Hybrid sky skips redundant overlap and keeps a supported inference for the boundary", () =>
        {
            var planes = new SemanticProbabilityPlanes(136, 128);
            var pixels = new SKColor[544 * 512];
            Check(HybridSkyRefinement.Plan(planes, pixels, 4, default).Count == 0, "Confident ground needs no tile");
            for (var y = 0; y < planes.Height; y++)
            {
                planes.Sky.AsSpan(y * 136 + 40, 16).Fill(.5f);
            }

            var selected = HybridSkyRefinement.Plan(planes, pixels, 4, default);
            Check(selected.SequenceEqual([new SemanticTileOrigin(32, 0)]), "Tied tiles must not both discard the shared region");
            Array.Clear(planes.Sky);
            planes.Sky[12 * 136 + 50] = .5f;
            Check(HybridSkyRefinement.Plan(planes, pixels, 4, default).Count == 0, "A single uncertain cell can use guidance");
        });
        tests.Run("Hybrid sky isolates its cache and preserves material inference", () =>
        {
            var settings = new Settings { SemanticMode = SemanticMode.Hybrid };
            var plan = new SemanticInferencePlan(settings);
            Check(plan.HybridSky && plan.CacheVersion == "echo-semantic-hybrid-sky-v1", "Isolate hybrid predictions");
            foreach (var material in new[] { "matching", "vegetation", "recovery" })
            {
                settings.ExcludeVegetationFromMatching = material == "matching";
                settings.OptimiseVegetation = material == "vegetation";
                settings.RecoverCliffDepth = material == "recovery";
                var full = new SemanticInferencePlan(settings);
                Check(!full.HybridSky && full.CacheVersion == "echo-semantic-adaptive-materials-v1", "Preserve " + material);
            }
        });
        tests.Run("Only reliable observed foreground can protect a disputed skyline cell", () =>
        {
            var photo = new Photo { Id = "a", Width = 80, Height = 10 };
            var scene = new ReconstructionScene
            {
                Cameras = [new CameraPose { ImageId = "a" }, new CameraPose { ImageId = "b", Centre = [1, 0, 0] }]
            };
            CloudPoint Match(int x, double z = 5, double error = 0) => new()
            {
                ImageA = "a",
                ImageB = "b",
                PixelA = [x, 5],
                PixelB = [x - 1, 5],
                Position = [0, 0, z],
                Error = error
            };

            scene.Points.Add(Match(5));
            scene.Points.Add(Match(15));
            scene.Points.Add(Match(25));
            scene.Points.Add(Match(35));
            scene.Points.Add(Match(55, 10000));
            scene.Points.Add(Match(65, error: 5));
            scene.Points.Add(Match(75));
            var index = new SkyObservationIndex(scene, default);
            var map = new SemanticMap { ImageId = "a", Width = 8, Height = 1, Sky = [0, 220, 255, 220, 255, 220, 220, 0] };
            var corrected = index.Protect(photo, map, default, out var count);
            Check(count == 1 && corrected.Sky[1] == 203, "A measured edge must survive both sky consumers");
            Check(map.Sky[1] == 220 && corrected.Sky[2] == 255, "Keep shared probabilities and confident sky");
            Check(corrected.Sky[3] == 220, "An earlier correction must not grow the protected area");
            Check(corrected.Sky[5] == 220 && corrected.Sky[6] == 220, "Reject low parallax or poor matches");
            Expect<OperationCanceledException>(() => index.Protect(photo, map, new CancellationToken(true), out _));
        });
        tests.Run("Overlapping semantic tiles blend without seams or gaps", () =>
        {
            var accumulator = new SemanticTileAccumulator(48, 32);
            SemanticMap Tile(byte vegetation) => new()
            {
                ImageId = "image",
                Width = 32,
                Height = 32,
                Vegetation = Enumerable.Repeat(vegetation, 1024).ToArray(),
                Rock = Enumerable.Repeat((byte)(255 - vegetation), 1024).ToArray(),
                Sky = new byte[1024]
            };
            accumulator.Add(Tile(255), 0, 0);
            accumulator.Add(Tile(0), 16, 0);
            var planes = accumulator.Build();
            Check(planes.Vegetation[0] == 1 && planes.Vegetation[47] == 0, "Image edges keep each tile's evidence");
            var middle = planes.Vegetation.Skip(16).Take(16).ToArray();
            Check(middle.Zip(middle.Skip(1)).All(pair => pair.First >= pair.Second), "The overlap fades smoothly between tiles");
            Check(planes.Vegetation.Zip(planes.Rock).All(pair => Math.Abs(pair.First + pair.Second - 1) < 1e-5), "Blending keeps probabilities normalised");
        });
        tests.Run("Photographed green raises vegetation on slopes the scene model calls rock", () =>
        {
            var pixels = new SkiaSharp.SKColor[16];
            for (var index = 0; index < pixels.Length; index++)
            {
                pixels[index] = index % 4 < 2 ? new SkiaSharp.SKColor(70, 120, 50) : new SkiaSharp.SKColor(200, 140, 90);
            }

            var green = VegetationColourIndex.GreenFraction(pixels, 4, 4, 2);
            Check(green.SequenceEqual(new float[] { 1, 0, 1, 0 }), "Foliage is green while orange sandstone is not");
            Check(!VegetationColourIndex.IsGreen(new SkiaSharp.SKColor(120, 120, 125)), "Grey rock is not foliage");
            Check(!VegetationColourIndex.IsGreen(new SkiaSharp.SKColor(5, 15, 5)), "Near-black shadow is not foliage");
            var planes = new SemanticProbabilityPlanes(4, 1);
            planes.Rock[0] = .9f;
            planes.Rock[1] = .9f;
            planes.Sky[2] = 1;
            planes.Vegetation[3] = .8f;
            VegetationColourIndex.Fuse(planes, new float[] { 1, 0, 1, 0 });
            Check(planes.Vegetation[0] == 1 && planes.Rock[0] == 0, "A green \"mountain\" becomes vegetation");
            Check(planes.Vegetation[1] == 0 && Math.Abs(planes.Rock[1] - .9f) < 1e-6, "Bare rock keeps its rock evidence");
            Check(planes.Vegetation[2] == 0 && planes.Sky[2] == 1, "Green never overrides sky");
            Check(Math.Abs(planes.Vegetation[3] - .8f) < 1e-6, "Model vegetation is never lowered by colour");
            var tilePlanes = new SemanticProbabilityPlanes(2, 1);
            tilePlanes.Vegetation[1] = .9f;
            tilePlanes.MergeContextRock(new SemanticMap { Width = 2, Height = 2, Rock = [230, 230, 230, 230], Vegetation = new byte[4], Sky = new byte[4] });
            Check(tilePlanes.Rock[0] > .85f, "Whole-photo context restores cliff rock that a close-up tile left uncertain");
            Check(tilePlanes.Rock[1] <= .1f + 1e-6, "Context rock never outweighs fine vegetation evidence");
        });
        tests.Run("Cloud material sampling preserves paged evidence with and without a memory reservation", () =>
        {
            var directory = Directory.CreateTempSubdirectory("echo-cloud-planes-");
            try
            {
                const int budget = 1 << 20;
                using var session = new BulkDataSession(budget, budget);
                using var work = new WorkBuffers(session, directory.FullName);
                var vegetation = session.Open(Path.Combine(directory.FullName, "vegetation"), new ByteRecordCodec(), writable: true);
                var rock = session.Open(Path.Combine(directory.FullName, "rock"), new ByteRecordCodec(), writable: true);
                vegetation.AddRange([0, 4, 8, 12]);
                rock.AddRange([20, 16, 12, 8]);
                var sky = session.Open(Path.Combine(directory.FullName, "sky"), new ByteRecordCodec(), writable: true);
                sky.AddRange([255, 220, 0, 10]);
                var map = new SemanticMap { Width = 2, Height = 2, VegetationSamples = vegetation, RockSamples = rock, SkySamples = sky };
                var sources = new Dictionary<string, SemanticMap> { ["view"] = map };
                var available = work.AvailableMemoryBytes;
                using (var pressure = work.TryReserveMemory(budget * 3 / 4))
                {
                    Check(pressure != null, "Test must exhaust the scratch budget");
                    using var fallback = new SemanticPlaneLease(sources, work, default, vegetation: true, rock: true);
                    Check(fallback.Maps["view"] == map, "Insufficient memory must retain the paged map");
                    Verify(map);
                }

                using (var reservation = new SemanticPlaneLease(sources, work, default, vegetation: true, rock: true))
                {
                    Check(work.AvailableMemoryBytes == available - 8, "Reserve both planes");
                    var loaded = reservation.Maps["view"];
                    Check(loaded.SkySamples == sky && loaded.VegetationSamples is byte[] && loaded.RockSamples is byte[], "Load only available maps");
                    Check(map.VegetationSamples == vegetation && map.RockSamples == rock, "Do not replace shared paged samples");
                    Verify(loaded);
                }

                using (var texture = new SemanticPlaneLease(sources, work, default, includeSky: true))
                {
                    var loaded = texture.Maps["view"];
                    Check(work.AvailableMemoryBytes == available - 4 && loaded.VegetationSamples == vegetation, "Only reserve sky for texture");
                    Check(loaded.SkySamples is byte[] && loaded.SkySamples.SequenceEqual(sky), "Preserve the sky mask");
                }

                using (var pressure = work.TryReserveMemory(budget * 3 / 4 - 8))
                {
                    using var mesh = new SemanticPlaneLease(sources, work, default, vegetation: true, rock: true, includeSky: true);
                    var loaded = mesh.Maps["view"];
                    Check(loaded.SkySamples == sky && loaded.RockSamples is byte[], "Keep materials resident when sky does not fit");
                }

                Check(work.AvailableMemoryBytes == available, "Return the reservation after labelling");
            }
            finally
            {
                directory.Delete(true);
            }

            void Verify(SemanticMap map)
            {
                Check(SemanticProbabilities.TrySampleMaterials(map, .375, .625, out var leaf, out var stone)
                    && leaf == 7.0 / 255 && stone == 13.0 / 255, "Both planes use the same subpixel weights");
                Check(SemanticProbabilities.TrySampleMaterials(map, 0, .999, out leaf, out stone)
                    && leaf == 8.0 / 255 && stone == 12.0 / 255, "Clamp valid edge samples");
                Check(!SemanticProbabilities.TrySampleMaterials(map, 1, .5, out _, out _), "Reject outside evidence");
                Check(!SemanticProbabilities.TrySampleMaterials(map, .5, double.NaN, out _, out _), "Reject invalid projections");
            }
        });
        tests.Run("Paired cloud projection preserves scalar coordinates and visibility for both lanes", () =>
        {
            var camera = new CameraPose
            {
                Centre = [121.1, 77.5, -13.6],
                Rotation = [.8, .6, 0, -.6, .8, 0, 0, 0, 1]
            };
            var projector = new CameraProjector(new Photo { Width = 4032, Height = 2280, FocalPixels = 2261.5 }, camera);
            var random = new Random(813);
            V3 Sample() => new(random.NextDouble() * 204, random.NextDouble() * 300, random.NextDouble() * 40 - 20);
            for (var i = 0; i < 1024; i++)
            {
                var left = Sample();
                var right = Sample();
                projector.ProjectPair(left, right, out var a, out var b);
                Check(projector.Project(left) == (a.Z > 1e-8 ? a : null), "First paired projection changed");
                Check(projector.Project(right) == (b.Z > 1e-8 ? b : null), "Second paired projection changed");
            }
        });
        tests.Run("Dense-cloud points carry their source pixel's label into a sparse grid", () =>
        {
            Check(CloudSemanticCellKey.TryPack(-3, 7, -1048576, out var key), "Keys address negative cells");
            CloudSemanticCellKey.Unpack(key, out var x, out var y, out var z);
            Check(x == -3 && y == 7 && z == -1048576, "Cell keys round-trip");
            Check(!CloudSemanticCellKey.TryPack(0, 0, 1L << 21, out _), "Out-of-range cells are rejected");

            SemanticMap Map(byte vegetation, byte rock) => new()
            {
                ImageId = "image",
                Width = 4,
                Height = 4,
                Vegetation = Enumerable.Repeat(vegetation, 16).ToArray(),
                Rock = Enumerable.Repeat(rock, 16).ToArray(),
                Sky = new byte[16]
            };
            CloudSemanticSource Source(double centreX, SemanticMap map) => new(
                new CameraProjector(new Photo { Width = 32, Height = 32, FocalPixels = 32 }, new CameraPose { Centre = [centreX, 0, 0] }),
                32, 32, map);
            var sources = new[] { Source(-1, Map(255, 0)), Source(1, Map(230, 0)), Source(0, Map(0, 255)), null };
            var accumulator = new CloudSemanticAccumulator(1, sources);
            var samples = new[]
            {
                new DenseSample(.2f, .2f, 10.2f, 0, 0, 0, 0, 1),
                new DenseSample(.3f, .3f, 10.3f, 0, 0, 0, 0, 1),
                new DenseSample(.4f, .4f, 10.4f, 0, 0, 0, 1, 1),
                new DenseSample(.5f, .5f, 10.5f, 0, 0, 0, 1, 1),
                new DenseSample(1.5f, .5f, 10.5f, 0, 0, 0, 0, 1),
                new DenseSample(1.6f, .5f, 10.5f, 0, 0, 0, 0, 1),
                new DenseSample(1.7f, .5f, 10.5f, 0, 0, 0, 0, 1),
                new DenseSample(1.8f, .5f, 10.5f, 0, 0, 0, 0, 1),
                new DenseSample(.2f, 3.5f, 10.5f, 0, 0, 0, 0, 1),
                new DenseSample(.3f, 3.5f, 10.5f, 0, 0, 0, 1, 1),
                new DenseSample(.4f, 3.5f, 10.5f, 0, 0, 0, 2, 1),
                new DenseSample(.5f, 3.5f, 10.5f, 0, 0, 0, 2, 1),
                new DenseSample(.5f, .5f, 10.5f, 0, 0, 0, 3, 1)
            };
            accumulator.Add(samples, samples.Length, default);
            Check(accumulator.LabelledPoints == 12, "Points from photographs without labels are skipped");
            var grid = accumulator.Build();
            Check(grid.Keys.Length == 3 && grid.Keys.SequenceEqual(grid.Keys.Order()), "Cells are stored sorted");
            var many = Enumerable.Repeat(samples, 11000).SelectMany(block => block).ToArray();
            var merged = new CloudSemanticAccumulator(1, sources);
            merged.Add(many, many.Length, default);
            var repeated = merged.Build();
            Check(merged.LabelledPoints == 132000 && repeated.Keys.SequenceEqual(grid.Keys), "Partitioned reduction lost keys");
            Check(repeated.Counts.SequenceEqual(grid.Counts.Select(count => count * 11000)), "Partitioned counts changed");
            Check(repeated.MultipleViews.SequenceEqual(grid.MultipleViews), "Partitioned view evidence changed");
            Check(repeated.Vegetation.SequenceEqual(grid.Vegetation) && repeated.Rock.SequenceEqual(grid.Rock),
                "Partitioned probability values changed");
            var index = new CloudSemanticIndex(grid);
            var bush = index.Evidence(new V3(.5, .5, 10.5));
            Check(bush.IsVegetation && bush.Points == 4 && bush.MultipleViews, "Two photographs agreeing on foliage label vegetation");
            Check(!index.Evidence(new V3(1.5, .5, 10.5)).IsVegetation, "One photograph alone is not enough");
            Check(!index.Evidence(new V3(.5, 3.5, 10.5)).IsVegetation, "Rock in the same cell vetoes vegetation");
            Check(index.Evidence(new V3(40, 40, 40)).Points == 0, "Completed geometry without cloud points stays unknown");
            var surface = new Surface { Vertices = [[.5, .5, 10.5], [1.5, .5, 10.5], [40, 40, 40]] };
            Check(index.Label(surface, default).SequenceEqual(new[] { true, false, false }), "Mesh vertices take their cell's label");

            var file = Path.Combine(Path.GetTempPath(), $"echo-cloud-semantics-{Guid.NewGuid():N}.bin");
            try
            {
                cloudGrids.Write(file, grid, default);
                var copy = cloudGrids.Read(file, default);
                Check(copy.CellSize == grid.CellSize && copy.Keys.SequenceEqual(grid.Keys) && copy.Vegetation.SequenceEqual(grid.Vegetation)
                    && copy.Rock.SequenceEqual(grid.Rock) && copy.Counts.SequenceEqual(grid.Counts) && copy.MultipleViews.SequenceEqual(grid.MultipleViews),
                    "The grid file round-trips");
            }
            finally
            {
                File.Delete(file);
            }
        });
        tests.Run("Vegetation reduction removes polygons while rock and transition vertices remain fixed", () =>
        {
            var mesh = Grid();
            var labels = mesh.Vertices.Select(point => point[0] > 6).ToArray();
            var tolerances = SurfaceVegetationClassifier.Tolerances(mesh, labels, .1);
            var fixedVertices = mesh.Vertices.Where((_, index) => tolerances[index] == 0).ToArray();
            var reduced = simplifier.Reduce(mesh, mesh.Faces.Count, default, vertexTolerances: tolerances);
            Check(reduced.Faces.Count < mesh.Faces.Count - 20, "Vegetation interior should simplify");
            Check(fixedVertices.All(point => reduced.Vertices.Any(other => point.SequenceEqual(other))), "All locked vertices survive unchanged");
            Check(SurfaceTopologyBuilder.Build(reduced, default).Neighbours.Count(index => index < 0)
                == SurfaceTopologyBuilder.Build(mesh, default).Neighbours.Count(index => index < 0), "No new boundary holes");
        });
        tests.Run("Vegetation texel budget reduces chart area and preserves mixed charts", () =>
        {
            var plant = Patch(0);
            var mixed = Patch(1);
            mixed.Faces.Add(2);
            Check(TextureVegetationBudget.Apply([plant, mixed], [true, true, false], .5) == 1, "Only a pure vegetation chart is reduced");
            Check(plant.Bounds.Width * plant.Bounds.Height == 25, "Half linear resolution uses one quarter of the area");
            Check(plant.Coordinate(1, 0).X == 5 && mixed.Bounds.Width == 10, "UV coordinates and bounds scale together; mixed chart unchanged");
        });
        tests.Run("Vegetation atlas budget caps dominant foliage without shrinking rock charts", () =>
        {
            var plant = Patch(0);
            plant.Bounds = new SkiaSharp.SKRect(0, 0, 1000, 1000);
            var rock = Patch(1);
            var scale = TextureVegetationBudget.ResolveScale([plant, rock], [true, false], .25);
            TextureVegetationBudget.Apply([plant, rock], [true, false], scale);
            var plantArea = (double)plant.Bounds.Width * plant.Bounds.Height;
            var rockArea = (double)rock.Bounds.Width * rock.Bounds.Height;
            Check(Math.Abs(plantArea / (plantArea + rockArea) - .1) < 1e-6,
                "Dominant vegetation receives ten percent of chart content area");
            Check(rock.Bounds.Width == 10, "Rock chart resolution is unchanged");
            Check(TextureVegetationBudget.ResolveScale([plant], [true], .25) == .25,
                "Vegetation-only scenes retain a useful representation");
            Check(TextureVegetationBudget.ResolveScale([plant, rock], [true, false], 1) == 1,
                "Explicit full quality remains full quality");
        });
        tests.Run("Coarse foliage can simplify open edges while rock transitions stay locked", () =>
        {
            var mesh = Grid();
            var labels = mesh.Vertices.Select(point => point[0] > 6).ToArray();
            var tolerances = SurfaceVegetationClassifier.Tolerances(mesh, labels, 1, preserveOpenBoundaries: false);
            var protectedFaces = mesh.Faces.Where(face => face.Any(vertex => !labels[vertex])).ToArray();
            Check(protectedFaces.All(face => face.All(vertex => tolerances[vertex] == 0)),
                "Every material transition remains locked");
            var strict = SurfaceVegetationClassifier.Tolerances(mesh, labels, 1);
            Check(tolerances.Where((value, index) => value > strict[index]).Any(),
                "Open vegetation edges no longer consume a mandatory ring of triangles");
            var reduced = simplifier.Reduce(mesh, mesh.Faces.Count, default, vertexTolerances: tolerances);
            Check(reduced.Faces.Count < mesh.Faces.Count * .8, "Coarse foliage substantially reduces the mesh");
            Check(protectedFaces.All(face => face.All(vertex => reduced.Vertices.Any(point => point.SequenceEqual(mesh.Vertices[vertex])))),
                "Protected rock positions survive simplification");
        });
        tests.Run("UV chart growth separates vegetation budgets without merging uncertain rock faces", () =>
        {
            var mesh = Grid();
            mesh.SourceImages = Enumerable.Repeat("", mesh.Faces.Count).ToList();
            var vegetation = mesh.Faces.Select(face => face.All(vertex => mesh.Vertices[vertex][0] > 6)).ToArray();
            var patches = charts.Build(new ProjectData(), new ReconstructionScene(), mesh, default, vegetation);
            Check(patches.Count > 1, "Different material budgets form distinct charts");
            Check(patches.All(patch => patch.Faces.All(face => vegetation[face] == vegetation[patch.Faces[0]])), "No chart crosses a material-budget boundary");
            Check(patches.Sum(patch => patch.Faces.Count) == mesh.Faces.Count, "Every triangle keeps a UV assignment");
        });
        tests.Run("Vegetation atlas allocation preserves rock density and declines excessive chart padding", () =>
        {
            var mesh = Grid();
            mesh.SourceImages = mesh.Faces.Select(_ => "").ToList();
            var project = new ProjectData();
            project.Settings.TextureSize = 256;
            project.Settings.TextureGutter = 2;
            project.Settings.TextureChartFaces = 32;
            var vegetation = mesh.Faces.Select(face => face.All(vertex => mesh.Vertices[vertex][0] > 6)).ToArray();
            var messages = new List<string>();
            project.Settings.VegetationTextureScale = 1;
            var fullQuality = layouts.Plan(project, new ReconstructionScene(), mesh, default, progress: messages.Add, vegetationFaces: vegetation);
            Check(fullQuality.VegetationChartCount == 0 && !messages.Any(message => message.StartsWith("Comparing vegetation")),
                "An explicit full-quality setting skips additional vegetation layouts");
            project.Settings.VegetationTextureScale = .65;
            project.Settings.TexturePackingDivisor = 0;
            var layout = layouts.Plan(project, new ReconstructionScene(), mesh, default, vegetationFaces: vegetation);
            Check(layout.VegetationChartCount > 0, "Vegetation regions receive a smaller texture budget");
            Check(layout.TexelsPerWorldUnit >= layout.BaselineTexelsPerWorldUnit, "Rock density cannot regress");
            Check(layout.Patches.Sum(patch => patch.Faces.Count) == mesh.Faces.Count, "Every triangle remains textured");

            project.Settings.TextureGutter = 16;
            project.Settings.TextureChartFaces = 512;
            var fragmented = Enumerable.Range(0, mesh.Faces.Count).Select(face => face % 2 == 0).ToArray();
            var fallback = layouts.Plan(project, new ReconstructionScene(), mesh, default, vegetationFaces: fragmented);
            Check(fallback.VegetationChartCount == 0, "Unpackable fragmented vegetation keeps the valid original layout");
            Check(fallback.TexelsPerWorldUnit == fallback.BaselineTexelsPerWorldUnit, "Padding fallback preserves full detail");
        });
        tests.Run("Vegetation labels need independent visible depth agreement and reject rock disagreement", () =>
        {
            var project = new ProjectData();
            var scene = new ReconstructionScene();
            var maps = new List<DepthMap>();
            var semantics = new Dictionary<string, SemanticMap>();
            for (var index = 0; index < 3; index++)
            {
                var id = index.ToString();
                project.Images.Add(new Photo { Id = id, Width = 32, Height = 32, FocalPixels = 32 });
                scene.Cameras.Add(new CameraPose { ImageId = id, Centre = [index - 1, 0, 0] });
                maps.Add(new DepthMap { ImageId = id, Width = 32, Height = 32, Depth = Enumerable.Repeat(10f, 1024).ToArray() });
                semantics.Add(id, new SemanticMap { ImageId = id, Width = 4, Height = 4, Vegetation = Enumerable.Repeat((byte)255, 16).ToArray(), Rock = new byte[16] });
            }

            var surface = new Surface { Vertices = [[0, 0, 10]] };
            Check(SurfaceVegetationClassifier.Classify(surface, project, scene, maps, semantics, default)[0], "Three consistent vegetation views");
            semantics["2"].Rock = Enumerable.Repeat((byte)255, 16).ToArray();
            Check(!SurfaceVegetationClassifier.Classify(surface, project, scene, maps, semantics, default)[0], "Confident rock vetoes simplification");
            maps[2].Depth = Enumerable.Repeat(2f, 1024).ToArray();
            Check(SurfaceVegetationClassifier.Classify(surface, project, scene, maps, semantics, default)[0], "Occluded rock evidence must not vote");
            maps[1].Depth = new float[1024];
            Check(!SurfaceVegetationClassifier.Classify(surface, project, scene, maps, semantics, default)[0], "One visible view is insufficient");
        });
        tests.Run("Completed vegetation uses visible photographs but cannot borrow labels through an occluder", () =>
        {
            var project = new ProjectData();
            var scene = new ReconstructionScene();
            var maps = new List<DepthMap>();
            var semantics = new Dictionary<string, SemanticMap>();
            foreach (var id in new[] { "left", "right" })
            {
                project.Images.Add(new Photo { Id = id, Width = 32, Height = 32, FocalPixels = 32 });
                scene.Cameras.Add(new CameraPose { ImageId = id, Centre = [id == "left" ? -1 : 1, 0, 0] });
                maps.Add(new DepthMap { ImageId = id, Width = 32, Height = 32, Depth = new float[1024] });
                semantics.Add(id, new SemanticMap
                {
                    ImageId = id,
                    Width = 4,
                    Height = 4,
                    Vegetation = Enumerable.Repeat((byte)255, 16).ToArray(),
                    Rock = new byte[16]
                });
            }

            var surface = new Surface
            {
                Vertices = [[-.5, -.5, 10], [.5, -.5, 10], [0, .5, 10]],
                Faces = [[0, 1, 2]]
            };
            Check(SurfaceVegetationClassifier.Classify(surface, project, scene, maps, semantics, default).All(value => value),
                "Two visible photographs can classify an already completed patch");
            surface.Vertices = [.. surface.Vertices, [-5, -5, 5], [5, -5, 5], [0, 5, 5]];
            surface.Faces.Add([3, 4, 5]);
            Check(SurfaceVegetationClassifier.Classify(surface, project, scene, maps, semantics, default).Take(3).All(value => !value),
                "Occluded vegetation labels cannot simplify the hidden surface");
            Check(SurfaceVegetationClassifier.Classify(surface, project, scene, maps, semantics, default, canopyDepthTolerance: 1).Take(3).All(value => !value),
                "A distant occluder still hides the surface from canopy classification");
            surface.Vertices = [.. surface.Vertices.Take(3), [-5, -5, 9.6], [5, -5, 9.6], [0, 5, 9.6]];
            Check(SurfaceVegetationClassifier.Classify(surface, project, scene, maps, semantics, default).Take(3).All(value => !value),
                "Without canopy tolerance, nearby leaves still occlude");
            Check(SurfaceVegetationClassifier.Classify(surface, project, scene, maps, semantics, default, canopyDepthTolerance: 1).Take(3).All(value => value),
                "Points inside a canopy take the label of the leaves in front of them");
        });
        tests.Run("Cliff recovery uses fine stereo detail, preserves existing samples and refuses unsupported gaps", VerifyRecovery);
        tests.Run("Texture vegetation follows its baked photograph while geometry boundaries stay protected", () =>
        {
            var fixture = new VegetationTextureFixture();
            var vertices = SurfaceVegetationClassifier.Classify(fixture.Surface, fixture.Project, fixture.Scene, fixture.Maps, fixture.Semantics, default);
            Check(vertices.All(value => !value), "Rock corners must remain locked for simplification");
            fixture.Semantics["right"].Vegetation = new byte[4096];
            fixture.Semantics["right"].Rock = Enumerable.Repeat((byte)255, 4096).ToArray();
            var faces = TextureVegetationClassifier.Classify(fixture.Project, fixture.Scene, fixture.Surface, fixture.Semantics, default);
            Check(faces.SequenceEqual(new[] { true, false }), "Classify the selected photograph's vegetation while preserving rock texels");
            fixture.Surface.SourceImages[0] = "right";
            Check(!TextureVegetationClassifier.Classify(fixture.Project, fixture.Scene, fixture.Surface, fixture.Semantics, default)[0],
                "A changed photographic assignment must change the texture material label");
        });
        tests.Run("Texture vegetation requires evidence across the triangle and retains unknown surfaces", () =>
        {
            var fixture = new VegetationTextureFixture();
            fixture.Surface.Vertices[0] = [-3, -3, 10];
            fixture.Surface.Vertices[1] = [3, -3, 10];
            fixture.Surface.Vertices[2] = [0, 3, 10];
            Check(!TextureVegetationClassifier.Classify(fixture.Project, fixture.Scene, fixture.Surface, fixture.Semantics, default)[0],
                "A green centre must not downscale a mostly rocky triangle");
            fixture = new VegetationTextureFixture();
            fixture.Surface.SourceImages[0] = "";
            Check(!TextureVegetationClassifier.Classify(fixture.Project, fixture.Scene, fixture.Surface, fixture.Semantics, default)[0],
                "Inferred colour has no photographic vegetation evidence");
            fixture.Surface.SourceImages[0] = "left";
            fixture.Semantics.Remove("left");
            Check(!TextureVegetationClassifier.Classify(fixture.Project, fixture.Scene, fixture.Surface, fixture.Semantics, default)[0],
                "Missing semantics must preserve full texture detail");
        });
    }

    private void VerifyRecovery()
    {
        var store = stores.Open(Path.Combine(Path.GetTempPath(), "echo-cliff-recovery-" + Guid.NewGuid().ToString("N")));
        store.Init();
        try
        {
            var project = new ProjectData { Settings = new Settings { DepthSuppressSky = true } };
            var scene = new ReconstructionScene();
            var maps = new List<DepthMap>();
            using var texture = new SKBitmap(320, 192);
            var random = new Random(43);
            for (var y = 0; y < texture.Height; y++)
            {
                for (var x = 0; x < texture.Width; x++)
                {
                    var value = (byte)random.Next(30, 220);
                    texture.SetPixel(x, y, new SKColor(value, value, value));
                }
            }

            foreach (var shift in new[] { 0, -12, 12 })
            {
                var id = shift.ToString();
                using var image = new SKBitmap(320, 192);
                for (var y = 0; y < image.Height; y++)
                {
                    for (var x = 0; x < image.Width; x++)
                    {
                        image.SetPixel(x, y, texture.GetPixel(Math.Clamp(x + shift, 0, 319), y));
                    }
                }

                images.Save(image, store.PathFor(id + ".png"), SKEncodedImageFormat.Png);
                project.Images.Add(new Photo { Id = id, Source = id + ".png", Width = 320, Height = 192, FocalPixels = 240 });
                scene.Cameras.Add(new CameraPose { ImageId = id, Centre = [shift / 24.0, 0, 0] });
                maps.Add(new DepthMap
                {
                    ImageId = id,
                    Width = 160,
                    Height = 96,
                    Depth = Enumerable.Repeat(10f, 160 * 96).ToArray(),
                    Confidence = Enumerable.Repeat(.9f, 160 * 96).ToArray()
                });
            }

            var source = maps[0];
            for (var y = 45; y < 49; y++)
            {
                for (var x = 78; x < 82; x++)
                {
                    source.Depth[y * 160 + x] = 0;
                    source.Confidence[y * 160 + x] = 0;
                }
            }

            var semantics = new SemanticMap
            {
                ImageId = "0",
                Width = 16,
                Height = 16,
                Rock = Enumerable.Repeat((byte)255, 256).ToArray(),
                Vegetation = new byte[256]
            };
            var recovered = recovery.Recover(store, project, scene, source, maps, semantics, default);
            Check(recovered.SourceImageWidth == 320 && recovered.RecoveredSamples >= 12, "Fine photographs should recover the interior gap");
            for (var index = 0; index < source.Depth.Length; index++)
            {
                if (source.Depth[index] > 0)
                {
                    Check(source.Depth[index] == recovered.Map.Depth[index] && source.Confidence[index] == recovered.Map.Confidence[index], "Original samples must remain bitwise unchanged");
                }
                else if (recovered.Map.Depth[index] > 0)
                {
                    Check(Math.Abs(recovered.Map.Depth[index] - 10) < .03, "Recovered samples agree with the known ten-metre plane");
                }
            }

            semantics.Sky = Enumerable.Repeat((byte)255, 256).ToArray();
            Check(recovery.Recover(store, project, scene, source, maps, semantics, default).RecoveredSamples == 0, "Sky veto prevents recovery from refilling masked pixels even with conflicting rock labels");
            semantics.Sky = [];
            maps[2].Depth = new float[source.Depth.Length];
            Check(recovery.Recover(store, project, scene, source, maps, semantics, default).RecoveredSamples == 0, "A single confirming view cannot fill a gap");
            maps[2].Depth = Enumerable.Repeat(10f, source.Depth.Length).ToArray();
            var unsupported = new DepthMap { Width = 160, Height = 96, Depth = (float[])source.Depth.Clone() };
            for (var y = 40; y < 55; y++)
            {
                for (var x = 78; x < 90; x++)
                {
                    unsupported.Depth[y * 160 + x] = 0;
                }
            }

            Check(CliffRecoverySearch.Anchor(unsupported, 79, 46) == 0, "One-sided silhouettes cannot seed recovery");
            using var blank = new SKBitmap(320, 192);
            blank.Erase(new SKColor(127, 127, 127));
            images.Save(blank, store.PathFor("0.png"), SKEncodedImageFormat.Png);
            Check(recovery.Recover(store, project, scene, source, maps, semantics, default).RecoveredSamples == 0, "Depth priors alone must not fabricate textureless geometry");
            semantics.Rock = new byte[256];
            Check(recovery.Recover(store, project, scene, source, maps, semantics, default).SearchedSamples == 0, "Unknown/vegetation regions are not cliff targets");
        }
        finally
        {
            Directory.Delete(store.Root, true);
        }
    }

    private Surface Grid()
    {
        var mesh = new Surface();
        for (var y = 0; y <= 12; y++)
        {
            for (var x = 0; x <= 12; x++)
            {
                mesh.Vertices.Add([x, y, .02 * Math.Sin(x) * Math.Sin(y)]);
            }
        }

        for (var y = 0; y < 12; y++)
        {
            for (var x = 0; x < 12; x++)
            {
                var a = y * 13 + x;
                mesh.Faces.Add([a, a + 1, a + 13]);
                mesh.Faces.Add([a + 1, a + 14, a + 13]);
            }
        }

        return mesh;
    }

    private TexturePatch Patch(int face)
    {
        var patch = new TexturePatch { Bounds = new SKRect(0, 0, 10, 10) };
        patch.Faces.Add(face);
        patch.Coordinates.Add(0, [0, 0]);
        patch.Coordinates.Add(1, [10, 10]);
        return patch;
    }
}
