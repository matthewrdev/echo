using System.Text.Json;
using System.Diagnostics;
using Echo.Imaging;
using Echo.Tiling;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline;
using Echo.Pipeline.Runs;
using Echo.Pipeline.Meshes;
using Echo.Pipeline.Tiles;
using Echo.Pipeline.Artifacts;
using Echo.Compute;
using Echo.Simplification;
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
    private readonly ICheckpointPayloadCopier payloads;
    private readonly ITileBoundaryDetector boundaries;
    private readonly IComputeService compute;
    private readonly IEdgeCollapse simplifier;

    public LodProcessingTests(IProjectStoreFactory stores, IRunContextFactory contexts, IFileOperations files,
        IRasterImageService images, IEnumerable<IPipelineStage> stages, ITileBuilder tiles, IJsonCodec json,
        ICheckpointPayloadCopier payloads, ITileBoundaryDetector boundaries, IComputeService compute,
        IEdgeCollapse simplifier)
    {
        this.stores = stores;
        this.contexts = contexts;
        this.files = files;
        this.tiles = tiles;
        this.json = json;
        this.images = images;
        this.payloads = payloads;
        this.boundaries = boundaries;
        this.compute = compute;
        this.simplifier = simplifier;
        texture = stages.Single(stage => stage.Name == "texture");
        export = stages.Single(stage => stage.Name == "export");
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Mesh refinement can skip replaced payload copies without modifying the prepared checkpoint", SelectivePayloadCopy);
        tests.Run("LOD settings preserve legacy snapshots and round-trip enabled and disabled configurations", Snapshot);
        tests.Run("LOD levels share scene-wide budgets across subdivisions and mixed viewer cuts", Budgets);
        tests.Run("LOD reduction joins photograph seams while retaining real boundaries", PhotographSeams);
        tests.Run("Large LOD boundary scans preserve perimeter vertices and support cancellation", Boundaries);
        tests.Run("LOD tile work reports geometry progress before saving without changing results", Progress);
        tests.Run("Interrupted LOD builds resume completed tiles and reject stale or corrupt checkpoints", Resume);
        tests.Run("Parallel LOD tiles preserve deterministic geometry and bounded worker admission", ParallelTiles);
        tests.Run("Metal LOD boundaries exactly match CPU manifold and non-manifold edges", MetalBoundaries);
        tests.Run("Parallel overview collapse preserves locked borders and deterministic regional results", ParallelOverview);
        tests.Run("LOD processing textures saved tile geometry and packages native tiles", Pipeline);
        tests.Run("LOD texture progress distinguishes shared exposure, tile phases and saved checkpoints", TextureProgress);
    }

    internal void Benchmark()
    {
        var large = Grid(256);
        Measure("boundary", () => TileGeometry.BoundaryVertices(large));
        var indices = Enumerable.Range(0, large.Faces.Count).ToArray();
        Measure("extract", () => TileGeometry.Extract(large, indices));
        MeasureTiles("partition", large, [131072, 131072, 131072, 131072]);
        MeasureTiles("simplify", Grid(96), [2048, 8192, 18432]);
    }

    private void SelectivePayloadCopy()
    {
        var directory = Path.Combine(Path.GetTempPath(), "echo-selective-copy-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = stores.Open(Path.Combine(directory, "scan"));
            store.Init();
            var run = new RunData { Id = Guid.NewGuid().ToString("N"), Snapshot = store.Load(), Target = "mesh" };
            using var context = contexts.Create(store, run, default, null);
            var prepared = context.Build("mesh-prepared", "copy-fixture", folder =>
            {
                files.AtomicData(Path.Combine(folder, "mesh.json"), Grid(4));
                files.AtomicJson(Path.Combine(folder, "mesh.report.json"), new Dictionary<string, string>());
                files.AtomicBytes(Path.Combine(folder, "mesh.ply"), [1, 2, 3]);
            });
            var source = store.PathFor(prepared);
            var original = Directory.GetFiles(source).ToDictionary(path => Path.GetFileName(path)!, files.HashFile);
            var excluded = new HashSet<string>(StringComparer.Ordinal) { "mesh.json", "mesh.ply" };
            foreach (var buffer in Directory.EnumerateFiles(source, "mesh-*.bin"))
            {
                excluded.Add(Path.GetFileName(buffer));
            }

            var destination = Path.Combine(directory, "refined");
            payloads.Copy(source, destination, default, excluded);
            Check(File.Exists(Path.Combine(destination, "mesh.report.json")), "Keep reports required by refinement");
            Check(excluded.All(file => !File.Exists(Path.Combine(destination, file))), "Copied a payload that refinement replaces");
            Check(original.All(file => files.HashFile(Path.Combine(source, file.Key!)) == file.Value), "Modified the prepared checkpoint");
            var geometry = context.ReadData<Surface>(Path.Combine(source, "mesh.json"));
            files.AtomicData(Path.Combine(destination, "mesh.json"), geometry);
            Check(context.ReadData<Surface>(Path.Combine(destination, "mesh.json")).Faces.Count == geometry.Faces.Count,
                "Immutable source geometry must remain readable while replacement data is saved");
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    private void TextureProgress()
    {
        var child = new TileNode("root-0", "root-0.glb", [[0, 0, 0], [1, 1, 1]], 0, 10, 0, []);
        var root = child with
        {
            Id = "root",
            Children = [child]
        };
        var updates = new List<OperationProgress>();
        var progress = new TileTextureProgress(root, new Settings(), updates.Add);
        progress.Shared(new OperationProgress("Seam sampling", "Sampling", 2, 5, "seams"));
        Check(updates[^1].StageStepIndex == 0 && updates[^1].Total == 5, "Shared exposure must retain its phase and counters");
        var rootProgress = progress.Begin(root, 0);
        rootProgress.Report(new OperationProgress("Atlas packing", "Packing charts", 5, 10, "charts"));
        var packing = updates[^1];
        Check(packing.Message.Contains("root") && packing.Message.Contains("Level 0") && packing.Message.Contains("0 of 2 saved"),
            "A tile operation must identify the tile, level and saved count");
        Check(packing.StageStepIndex == 1 && packing.Steps![packing.StepIndex!.Value] == "Atlas packing" && packing.Completed == 5,
            "Tile counters must describe the current phase rather than overall progress");
        Check(!packing.Steps!.Contains("Exposure correction") && !packing.Steps.Contains("Atlas variants"),
            "Tile phases must omit shared exposure and unused atlas variants");
        progress.Saved();
        Check(updates[^1].Completed == 1 && updates[^1].Total == 2 && updates[^1].Unit == "tiles", "Saved count must advance after persistence");
        progress.Begin(child, 1);
        Check(updates[^1].Message.Contains("root-0") && updates[^1].Message.Contains("Level 1") && updates[^1].Message.Contains("1 of 2 saved"),
            "The next tile must report progress across the hierarchy");
        progress.Saved();
        progress.SaveHierarchy();
        Check(updates[^1].StageStepIndex == 2, "Saving the hierarchy must be the final phase");
    }

    internal void BenchmarkParallel(bool terrain = false)
    {
        var surface = Grid(terrain ? 768 : 512);
        if (terrain)
        {
            foreach (var point in surface.Vertices)
            {
                point[2] = 24 * Math.Sin(point[0] * .02) * Math.Cos(point[1] * .015)
                    + 3 * Math.Sin(point[0] * .13 + point[1] * .11);
            }
        }

        var locked = new bool[surface.Vertices.Count];
        Measure("boundary-cpu-large", () => boundaries.Mark(surface, locked, ComputeBackend.Cpu, default, null));
        Measure("boundary-metal-large", () => boundaries.Mark(surface, locked, ComputeBackend.Metal, default, null));
        var budgets = new[] { surface.Faces.Count / 16, surface.Faces.Count / 4, surface.Faces.Count };
        foreach (var mode in new[] { "serial", "parallel-cpu", "parallel-metal" })
        {
            var options = mode == "serial" ? null : new TileBuildOptions
            {
                MaximumWorkers = 8,
                Backend = mode == "parallel-metal" ? ComputeBackend.Metal : ComputeBackend.Cpu
            };
            var clock = Stopwatch.StartNew();
            var root = tiles.Build(surface, budgets, (_, _) => { }, default, options: options);
            Console.WriteLine($"LOD large benchmark {mode}: {clock.Elapsed.TotalSeconds:F3}s; {surface.Faces.Count:N0} input triangles; {root.Triangles:N0} overview triangles");
        }
    }

    private void ParallelTiles()
    {
        var surface = Grid(128);
        var budgets = new[] { 4096, 8192, 16384, 32768 };
        var expected = new Dictionary<string, string>();
        var serial = tiles.Build(surface, budgets, (id, mesh) => expected.Add(id, files.Hash(mesh)), default,
            options: new TileBuildOptions { MaximumWorkers = 1 });
        var active = new HashSet<string>();
        var maximumActive = 0;
        var savedTiles = 0L;
        var parallel = tiles.Build(surface, budgets, (id, mesh) =>
        {
            Check(expected[id] == files.Hash(mesh), "Parallel tile geometry changed");
        }, default, progress: update =>
        {
            if (update.Operation == "LOD tile checkpoints")
            {
                Check(update.Completed >= savedTiles, "Parallel saved-tile progress went backwards");
                savedTiles = update.Completed!.Value;
            }

            if (!update.Operation.StartsWith("Tile ", StringComparison.Ordinal))
            {
                return;
            }

            var id = update.Operation.Split(' ')[1];
            if (update.Operation.EndsWith("Extract tile", StringComparison.Ordinal))
            {
                active.Add(id);
                maximumActive = Math.Max(maximumActive, active.Count);
            }
            else if (update.Operation.EndsWith("Save tile", StringComparison.Ordinal) && update.Completed == 1)
            {
                active.Remove(id);
            }
        }, options: new TileBuildOptions { MaximumWorkers = 4 });
        Check(files.Hash(serial) == files.Hash(parallel), "Parallel tile hierarchy changed");
        Check(savedTiles == expected.Count, "Progress must count completed checkpoints, not just scheduled tiles");
        Check(Environment.ProcessorCount == 1 || maximumActive > 1, "Independent tiles did not overlap");
        Check(TileWorkerPlanner.Count(new TileBuildOptions { MaximumWorkers = 8, MemoryBudgetBytes = 64 * 1024 * 1024 },
            surface.Faces.Count, surface.Vertices.Count, 85) == 1, "Low memory must restrict worker admission");
        using var cancelled = new CancellationTokenSource();
        try
        {
            tiles.Build(surface, budgets, (id, _) =>
            {
                if (id != "root")
                {
                    cancelled.Cancel();
                }
            }, cancelled.Token, options: new TileBuildOptions { MaximumWorkers = 4 });
            throw new InvalidOperationException("Parallel LOD ignored cancellation");
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void ParallelOverview()
    {
        var surface = Grid(512);
        var locked = TileGeometry.BoundaryVertices(surface);
        var serial = simplifier.ReduceWithLockedVertices(surface, 32768, locked, default, maximumWorkers: 1);
        var parallel = simplifier.ReduceWithLockedVertices(surface, 32768, locked, default, maximumWorkers: 4);
        Check(files.Hash(serial) == files.Hash(parallel), "Regional output depends on worker scheduling");
        Check(parallel.Faces.Count <= 32768, "Regional simplification exceeded its overview budget");
        var retained = parallel.Vertices.Select(point => string.Join(",", point)).ToHashSet(StringComparer.Ordinal);
        for (var index = 0; index < locked.Length; index++)
        {
            if (locked[index])
            {
                Check(retained.Contains(string.Join(",", surface.Vertices[index])), "A protected boundary vertex moved or disappeared");
            }
        }
    }

    private void MetalBoundaries()
    {
        using (var probe = compute.Open(ComputeBackend.Auto, default))
        {
            if (probe == null)
            {
                Console.WriteLine("SKIP Metal LOD boundaries: Metal unavailable");
                return;
            }
        }

        var surface = Grid(256);
        surface.Faces.Add([0, 1, 2]);
        surface.Faces.Add([0, 1, 2]);
        surface.Faces.Add([0, 1, 2]);
        surface.Faces.Add([4, 4, 5]);
        surface.Vertices.Add([100000000, -100000000, 5]);
        var expected = TileGeometry.BoundaryVertices(surface);
        var actual = new bool[expected.Length];
        for (var repeat = 0; repeat < 3; repeat++)
        {
            boundaries.Mark(surface, actual, ComputeBackend.Metal, default, null);
            Check(expected.AsSpan().SequenceEqual(actual), "Metal boundary incidence changed");
        }

        using var budget = compute.BeginScope(4);
        boundaries.Mark(surface, actual, ComputeBackend.Auto, default, null);
        Check(expected.AsSpan().SequenceEqual(actual), "Automatic boundary fallback changed flags");
    }

    private void Resume()
    {
        var directory = Path.Combine(Path.GetTempPath(), "echo-lod-resume-" + Guid.NewGuid().ToString("N"));
        var store = stores.Open(Path.Combine(directory, "scan"));
        store.Init("LOD resume");
        var surface = Grid(16);
        var expected = tiles.Build(surface, [256, 512], (_, _) => { }, default);
        var writes = 0;
        var preparedWrites = 0;
        var reused = 0;
        try
        {
            using var interrupted = new CancellationTokenSource();
            var committed = 0;
            try
            {
                Build([256, 512], interrupted.Token, (type, payload) =>
                {
                    var tileCommitted = type == "artifactCommitted" && payload.GetValueOrDefault("stage") as string == "mesh-tile";
                    if (tileCommitted && ++committed == 2)
                    {
                        interrupted.Cancel();
                    }
                });
                throw new InvalidOperationException("Expected an interrupted tile build");
            }
            catch (OperationCanceledException)
            {
            }

            Check(writes == 2 && preparedWrites == 1, "Completed tiles and prepared geometry must survive cancellation");
            var resumed = Build([256, 512], default, CountReuse);
            Check(writes == 5 && preparedWrites == 1 && reused == 2, "Resume must only generate the three missing tiles");
            Check(files.Hash(resumed) == files.Hash(expected), "Resume must preserve the uninterrupted tile hierarchy");
            reused = 0;
            Build([384, 512], default, CountReuse);
            Check(writes == 6 && preparedWrites == 1 && reused == 4, "A root budget edit must retain prepared geometry and unchanged leaf tiles");
            store.Edit(project => project.StageRevisions["mesh"] = "reset");
            Build([256, 512], default, null);
            Check(writes == 11 && preparedWrites == 2, "Explicit mesh reset must invalidate every internal checkpoint");
            // Corrupt every tile with this source to make the first visited tile deterministic.
            foreach (var path in Directory.GetDirectories(store.PathFor("artifacts/mesh-tile")))
            {
                File.AppendAllText(Path.Combine(path, "mesh.json"), "corrupt");
            }

            try
            {
                Build([256, 512], default, null);
                throw new InvalidOperationException("Corrupt tile checkpoint was reused");
            }
            catch (EchoException error)
            {
                Check(error.Message.Contains("Corrupt checkpoint", StringComparison.Ordinal), "Corrupt tiles must be rejected explicitly");
            }
        }
        finally
        {
            Directory.Delete(directory, true);
        }

        void CountReuse(string type, Dictionary<string, object?> payload)
        {
            if (type == "artifactReused" && payload.GetValueOrDefault("stage") as string == "mesh-tile")
            {
                reused++;
            }
        }

        TileNode Build(int[] budgets, CancellationToken cancellation, Action<string, Dictionary<string, object?>>? events)
        {
            var run = new RunData { Id = Guid.NewGuid().ToString("N"), Target = "mesh", Snapshot = store.Load() };
            using var context = contexts.Create(store, run, cancellation, record =>
            {
                if (record is RunEvent update)
                {
                    events?.Invoke(update.Type, update.Payload);
                }
            });
            context.Start();
            var prepared = context.Build("mesh-prepared", new Dictionary<string, object?> { ["geometry"] = "test" }, folder =>
            {
                preparedWrites++;
                files.AtomicData(Path.Combine(folder, "mesh.json"), surface, cancellation);
            });
            var destination = store.PathFor("resumed/" + run.Id);
            var checkpoint = new TileMeshCheckpointSession(context, prepared, destination, files, json, payloads,
                (_, folder, mesh) =>
                {
                    writes++;
                    files.AtomicData(Path.Combine(folder, "mesh.json"), mesh, cancellation);
                });
            return tiles.Build(surface, budgets, (_, _) => throw new InvalidOperationException("Checkpoint writer bypassed"),
                cancellation, progress: update => context.ReportOperation("mesh", update), checkpoint: checkpoint);
        }
    }

    private void Measure(string name, Action action)
    {
        action();
        for (var round = 0; round < 3; round++)
        {
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.StartNew();
            action();
            Console.WriteLine($"LOD benchmark {name}: {clock.Elapsed.TotalMilliseconds:F2} ms; {GC.GetAllocatedBytesForCurrentThread() - allocated:N0} allocated bytes");
        }
    }

    private void MeasureTiles(string name, Surface source, int[] budgets)
    {
        Measure(name, () => tiles.Build(source, budgets, (_, _) => { }, default));
        var hashes = new Dictionary<string, string>();
        var root = tiles.Build(source, budgets, (id, mesh) => hashes.Add(id, files.Hash(mesh)), default);
        Console.WriteLine($"LOD benchmark {name} geometry: {files.Hash(hashes)}; metadata: {files.Hash(root)}");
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
                new Settings { TextureJointSolve = false, TexturePackingDivisor = 0, SemanticResolutionDivisor = 0 },
                new Settings { TextureJointSolve = false, TexturePackingDivisor = 0, SemanticResolutionDivisor = 0, ProcessingKind = ProcessingKind.Lod, LodDepth = 3, LodTextureSize = 4096 },
                new Settings { TextureJointSolve = false, TexturePackingDivisor = 0, SemanticResolutionDivisor = 0, ProcessingKind = ProcessingKind.Model, LodDepth = 4, LodTextureSize = 1024 },
                new Settings { TextureJointSolve = false, TexturePackingDivisor = 0, SemanticResolutionDivisor = 0, ProcessingKind = ProcessingKind.Lod, FaceLimit = 1000, LodTriangleBudgets = [100, 400, 1000] }
            })
            {
                settings.SemanticMode = SemanticMode.Lightweight;
                settings.TextureReuseIslands = true;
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
                    "Automatic-packing snapshots must retain their legacy format.");
                Check(restored.SemanticMode == SemanticMode.Lightweight && restored.TextureReuseIslands,
                    "Snapshots predating classification and island settings must preserve their implicit behaviour.");
                Check(restored.TexturePackingDivisor == 0, "Legacy snapshots must retain automatic packing.");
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

        var updates = new List<OperationProgress>();
        var saved = new Dictionary<string, Surface>();
        var fallback = tiles.Build(Grid(4), [1, 32], (id, mesh) => saved.Add(id, mesh), default, progress: updates.Add);
        Check(fallback.Triangles > 1 && fallback.TriangleBudget == 1, "Unreachable targets must retain actual and requested triangle counts");
        Check(saved["root"].Faces.Count == fallback.Triangles && saved.Count == 5, "Unreachable targets must still save every tile");
        Check(updates.Any(update => update.Operation.Contains("LOD budget warning", StringComparison.Ordinal)), "Budget overruns must be reported");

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

    private void PhotographSeams()
    {
        var connected = Grid(32);
        var split = new Surface();
        foreach (var face in connected.Faces)
        {
            var first = split.Vertices.Count;
            foreach (var vertex in face)
            {
                split.Vertices.Add((double[])connected.Vertices[vertex].Clone());
            }

            split.Faces.Add([first, first + 1, first + 2]);
            split.SourceImages.Add("photo-" + split.Faces.Count % 2);
        }

        var joined = TileGeometryWeld.Join(split, default);
        Check(joined.Vertices.Count == connected.Vertices.Count, "Photograph seams must share geometric vertices");
        Check(joined.SourceImages.SequenceEqual(split.SourceImages), "Welding must retain photograph assignments in face order");
        var perimeter = TileGeometry.BoundaryVertices(connected);
        var root = tiles.Build(split, [256, 1024], (id, mesh) =>
        {
            if (id == "root")
            {
                for (var vertex = 0; vertex < perimeter.Length; vertex++)
                {
                    if (perimeter[vertex])
                    {
                        Check(mesh.Vertices.Any(point => point.SequenceEqual(connected.Vertices[vertex])),
                            "Joining photograph seams must retain real boundary vertices");
                    }
                }
            }
        }, default);
        Check(root.Triangles <= 256, "Artificial seams must not block the overview target");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        try
        {
            TileGeometryWeld.Join(split, stop.Token);
            throw new InvalidOperationException("Welding ignored cancellation");
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Boundaries()
    {
        const int divisions = 512;
        var surface = Grid(divisions);
        var clock = Stopwatch.StartNew();
        var updates = new List<OperationProgress>();
        var locked = TileGeometry.BoundaryVertices(surface, progress: updates.Add);
        Console.WriteLine($"  LOD boundary scan: {surface.Faces.Count:N0} triangles in {clock.Elapsed.TotalSeconds:F3}s");
        for (var y = 0; y <= divisions; y++)
        {
            for (var x = 0; x <= divisions; x++)
            {
                var outerColumn = x == 0 || x == divisions;
                var outerRow = y == 0 || y == divisions;
                Check(locked[y * (divisions + 1) + x] == (outerColumn || outerRow), "Only perimeter vertices are locked");
            }
        }

        Check(updates.Any(update => update.Completed > 0 && update.Completed < update.Total), "Boundary scanning reports intermediate progress");
        using var cancellation = new CancellationTokenSource();
        try
        {
            TileGeometry.BoundaryVertices(surface, cancellation.Token, update => cancellation.Cancel());
            throw new InvalidOperationException("Boundary scanning ignored cancellation");
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Progress()
    {
        var source = Grid(32);
        var baseline = new Dictionary<string, string>();
        var expected = tiles.Build(source, [256, 1024], (id, mesh) => baseline.Add(id, files.Hash(mesh)), default);
        var updates = new List<OperationProgress>();
        var meshProgress = new MeshProgress(new Settings { ProcessingKind = ProcessingKind.Lod }, updates.Add);
        meshProgress.Begin(MeshPhase.BuildLodTiles);
        var actual = tiles.Build(source, [256, 1024], (id, mesh) =>
        {
            Check(updates.Any(update => update.Operation.Contains("Count tile edges", StringComparison.Ordinal)), "Progress arrives before the first saved tile");
            Check(files.Hash(mesh) == baseline[id], "Progress reporting preserves tile geometry");
        }, default, progress: meshProgress.Report);
        Check(files.Hash(actual) == files.Hash(expected), "Progress reporting preserves tile metadata");
        Check(updates.Any(update => update.Operation.Contains("Collapse edges", StringComparison.Ordinal)), "Locked-boundary simplification forwards progress");
        Check(updates.All(update => update.StageSteps![update.StageStepIndex!.Value] == "Build LOD tiles"),
            "Tile processing has its own stage step instead of appearing to save");
        meshProgress.Begin(MeshPhase.SaveMesh);
        Check(updates[^1].Operation == "Save mesh" && updates[^1].StageSteps![^1] == "Save mesh", "Saving remains the final step");
        var model = new MeshProgress(new Settings { ProcessingKind = ProcessingKind.Model }, updates.Add);
        model.Begin(MeshPhase.SaveMesh);
        Check(!updates[^1].StageSteps!.Contains("Build LOD tiles"), "Single-model processing has no LOD step");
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
        var store = stores.Open(Path.Combine(directory, "scan"));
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
                project.Settings.TextureJointSolve = true;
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
            var tileRoot = tiles.Build(surface, [1, 256, 512], (id, geometry) =>
            {
                geometries.Add(id, geometry);
                geometry.SourceImages = Enumerable.Repeat("a", geometry.Faces.Count).ToList();
                files.AtomicData(store.PathFor("artifacts/mesh/test/tiles/" + id + "/mesh.json"), geometry);
            }, default);
            Check(tileRoot.Children.Sum(child => child.Triangles) > tileRoot.Triangles,
                "Leaf tiles must retain detail beyond the overview triangle budget.");
            Check(tileRoot.Triangles > tileRoot.TriangleBudget, "Pipeline must exercise an unreachable overview target");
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
            var jointTiles = Directory.GetDirectories(store.PathFor("artifacts/texture-tile")).ToHashSet();
            store.Edit(project => project.Settings.TextureJointSolve = false);
            var independent = Bake(store);
            Check(independent.Artifacts["mesh"] == tiled.Artifacts["mesh"], "Joint-solving changes preserve tile geometry");
            Check(independent.Artifacts["texture"] != tiled.Artifacts["texture"]
                && independent.Artifacts["export"] != tiled.Artifacts["export"], "Joint-solving changes invalidate tile textures and exports");
            var independentTiles = Directory.GetDirectories(store.PathFor("artifacts/texture-tile")).Where(path => !jointTiles.Contains(path)).ToArray();
            Check(independentTiles.Length > 0 && independentTiles.All(path =>
                json.Read<Artifact>(Path.Combine(path, "manifest.json")).AlgorithmVersion == "echo-tile-texture16-seam-stitching"),
                "Disabled joint solving regenerates tiles under the legacy independent-layout identity");
            store.Edit(project => project.Settings.TextureJointSolve = true);
            Check(Bake(store).Artifacts["texture"] == tiled.Artifacts["texture"], "Restoring joint solving reuses its original tile cache");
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
