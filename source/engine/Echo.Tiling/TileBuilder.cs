using Echo.Models;
using Echo.Meshing.Geometry;
using Echo.Simplification;
using Echo.Storage.Resources;
using System.Buffers;
using System.Runtime.InteropServices;

namespace Echo.Tiling;

public sealed class TileBuilder : ITileBuilder
{
    private readonly IEdgeCollapse simplifier;
    private readonly ITileBoundaryDetector boundaries;

    public TileBuilder(IEdgeCollapse simplifier, ITileBoundaryDetector boundaries)
    {
        this.simplifier = simplifier;
        this.boundaries = boundaries;
    }

    public TileNode Build(Surface source, IReadOnlyList<int> levelBudgets, Action<string, Surface> save,
        CancellationToken cancellation, WorkBuffers? work = null, Action<OperationProgress>? progress = null,
        ITileBuildCheckpoint? checkpoint = null, TileBuildOptions? options = null)
    {
        var validLevels = levelBudgets.Count is >= 2 and <= 5;
        for (var level = 0; level < levelBudgets.Count; level++)
        {
            validLevels &= levelBudgets[level] > 0;
        }
        if (!validLevels || source.Faces.Count == 0)
        {
            throw new EchoException("Tile processing requires a nonempty surface and two to five positive scene-wide level budgets.", 2);
        }

        for (var level = 1; level < levelBudgets.Count; level++)
        {
            if (levelBudgets[level] < levelBudgets[level - 1])
            {
                throw new EchoException("LOD triangle budgets must increase or stay equal toward the finest level.", 2);
            }
        }

        using var geometryWork = work?.CreateScope(preferResident: true);
        progress?.Invoke(new OperationProgress("Join photograph seams", "Restoring geometric connectivity before LOD reduction…"));
        source = TileGeometryWeld.Join(source, cancellation, geometryWork);
        progress?.Invoke(new OperationProgress("Plan LOD tiles", $"Dividing {source.Faces.Count:N0} triangles across {levelBudgets.Count} levels…"));
        var bounds = TileGeometry.Bounds(source);
        var region = new TileRegion(bounds[0][0], bounds[0][1], bounds[1][0], bounds[1][1]);
        var levels = new List<TilePlan>[levelBudgets.Count];
        for (var level = 0; level < levels.Length; level++)
        {
            levels[level] = [];
        }

        var faces = new List<int>(source.Faces.Count);
        for (var face = 0; face < source.Faces.Count; face++)
        {
            faces.Add(face);
        }

        var root = Plan(new SurfaceGeometryReader(source), faces, region, "root", 0, levels, cancellation);
        // Allocate from fine to coarse. A parent cannot consume more than its
        // children's combined allowance, so mixed viewer cuts remain bounded too.
        for (var level = levels.Length - 1; level >= 0; level--)
        {
            TileBudgetAllocator.Allocate(levels[level], levelBudgets[level], level);
        }

        var total = 0;
        for (var level = 0; level < levels.Length; level++)
        {
            total += levels[level].Count;
        }

        var schedule = new TilePlan[total];
        var cursor = 0;
        Flatten(root, schedule, ref cursor);
        var results = new TileGeometrySummary[total];
        var workers = TileWorkerPlanner.Count(options, source.Faces.Count, source.Vertices.Count, total);
        var reportGate = new object();
        var saveGate = new object();
        var completed = 0;
        void Report(OperationProgress update)
        {
            lock (reportGate)
            {
                progress?.Invoke(update);
            }
        }

        Report(new OperationProgress("Schedule LOD tiles", $"Building {total:N0} tiles with {workers} CPU workers."));
        // The overview uses the worker allowance for independent collapse regions.
        // Afterwards, independent tiles share that same allowance: no nested pools.
        Generate(root, work, options == null ? 0 : workers, cancellation);
        if (workers == 1)
        {
            for (var index = 1; index < schedule.Length; index++)
            {
                Generate(schedule[index], work, options == null ? 0 : 1, cancellation);
            }
        }
        else
        {
            // Create scopes on the coordinator. Each worker exclusively owns its scope.
            var scopes = new WorkBuffers?[workers];
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            try
            {
                for (var worker = 0; worker < workers; worker++)
                {
                    scopes[worker] = work?.CreateScope();
                }

                var next = 0;
                Parallel.For(0, workers, new ParallelOptions { CancellationToken = stop.Token, MaxDegreeOfParallelism = workers }, worker =>
                {
                    try
                    {
                        while (true)
                        {
                            stop.Token.ThrowIfCancellationRequested();
                            var index = Interlocked.Increment(ref next);
                            if (index >= schedule.Length)
                            {
                                break;
                            }

                            Generate(schedule[index], scopes[worker], 1, stop.Token);
                        }
                    }
                    catch
                    {
                        stop.Cancel();
                        throw;
                    }
                });
            }
            catch (AggregateException error)
            {
                cancellation.ThrowIfCancellationRequested();
                var failures = error.Flatten().InnerExceptions;
                foreach (var failure in failures)
                {
                    if (failure is not OperationCanceledException)
                    {
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                    }
                }

                throw;
            }
            finally
            {
                foreach (var scope in scopes)
                {
                    scope?.Dispose();
                }
            }
        }

        return Assemble(root, results);

        void Generate(TilePlan tile, WorkBuffers? workerWork, int collapseWorkers, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var updates = new TileBuildProgress(Report, total, tile.Index, () => Volatile.Read(ref completed));
            updates.Begin(tile);
            TileGeometrySummary GenerateGeometry(Action<Surface> persist) => BuildGeometry(source, tile, mesh =>
            {
                if (options?.ConcurrentPersistence == true)
                {
                    token.ThrowIfCancellationRequested();
                    persist(mesh);
                    return;
                }

                // Persistence callbacks may own mutable photograph or artifact state.
                lock (saveGate)
                {
                    token.ThrowIfCancellationRequested();
                    persist(mesh);
                }
            }, token, workerWork, updates, collapseWorkers, options?.Backend ?? ComputeBackend.Cpu);
            results[tile.Index] = checkpoint == null
                ? GenerateGeometry(mesh => save(tile.Id, mesh))
                : checkpoint.Build(tile.Id, tile.TriangleBudget, GenerateGeometry);
            Interlocked.Increment(ref completed);
            lock (reportGate)
            {
                var saved = Volatile.Read(ref completed);
                progress?.Invoke(new OperationProgress("LOD tile checkpoints", $"{saved:N0} of {total:N0} tiles saved.", saved, total, "tiles"));
            }
        }
    }

    private void Flatten(TilePlan tile, TilePlan[] schedule, ref int cursor)
    {
        tile.Index = cursor;
        schedule[cursor++] = tile;
        foreach (var child in tile.Children)
        {
            Flatten(child, schedule, ref cursor);
        }
    }

    private TilePlan Plan(SurfaceGeometryReader source, List<int> faces, TileRegion region, string id, int level,
        IReadOnlyList<List<TilePlan>> levels, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var tile = new TilePlan(id, level, faces);
        levels[level].Add(tile);
        if (level + 1 == levels.Count)
        {
            return tile;
        }

        var quadrants = new List<int>[4];
        var assignments = ArrayPool<byte>.Shared.Rent(faces.Count);
        try
        {
            Span<int> counts = stackalloc int[4];
            counts.Clear();
            var indices = CollectionsMarshal.AsSpan(faces);
            for (var index = 0; index < indices.Length; index++)
            {
                cancellation.ThrowIfCancellationRequested();
                var quadrant = TileGeometry.Quadrant(source, indices[index], region);
                assignments[index] = (byte)quadrant;
                counts[quadrant]++;
            }

            for (var quadrant = 0; quadrant < quadrants.Length; quadrant++)
            {
                quadrants[quadrant] = new List<int>(counts[quadrant]);
            }

            for (var index = 0; index < indices.Length; index++)
            {
                quadrants[assignments[index]].Add(indices[index]);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(assignments);
        }

        for (var index = 0; index < quadrants.Length; index++)
        {
            if (quadrants[index].Count > 0)
            {
                tile.Children.Add(Plan(source, quadrants[index], region.Child(index), id + "-" + index,
                    level + 1, levels, cancellation));
            }
        }

        return tile;
    }

    private TileNode Assemble(TilePlan tile, TileGeometrySummary[] results)
    {
        var geometry = results[tile.Index];
        var children = new TileNode[tile.Children.Count];
        var maximumError = 0.0;
        for (var index = 0; index < children.Length; index++)
        {
            children[index] = Assemble(tile.Children[index], results);
            maximumError = Math.Max(maximumError, children[index].Error);
        }

        var bounds = geometry.Bounds;
        var span = Math.Max(bounds[1][0] - bounds[0][0], bounds[1][1] - bounds[0][1]);
        var error = children.Length == 0 ? 0 : Math.Max(span / 128, maximumError * 1.05);
        return new TileNode(tile.Id, tile.Id + ".glb", bounds, error, geometry.Triangles, 0, children, TriangleBudget: tile.TriangleBudget);
    }

    private TileGeometrySummary BuildGeometry(Surface source, TilePlan tile, Action<Surface> save,
        CancellationToken cancellation, WorkBuffers? work, TileBuildProgress progress, int collapseWorkers, ComputeBackend backend)
    {
        var patch = TileGeometry.Extract(source, tile.Faces, cancellation: cancellation, work: work);
        var bounds = TileGeometry.Bounds(patch);
        int triangles;
        using (var tileWork = work?.CreateScope())
        {
            var mesh = Reduce(patch, tile.TriangleBudget, cancellation, tileWork, progress, collapseWorkers, backend);
            triangles = mesh.Faces.Count;
            if (triangles > tile.TriangleBudget)
            {
                progress.Report(new OperationProgress("LOD budget warning",
                    $"Keeping {triangles:N0} triangles for level {tile.Level}, tile {tile.Id}; target {tile.TriangleBudget:N0} cannot be reached while preserving topology and tile boundaries. Output will still be saved."));
            }

            progress.Report(new OperationProgress("Save tile", $"Assigning photographs and saving {triangles:N0} triangles…", 0, 1, "tiles"));
            save(mesh);
            progress.Report(new OperationProgress("Save tile", $"Saved {triangles:N0} triangles.", 1, 1, "tiles"));
        }

        return new TileGeometrySummary(bounds, triangles);
    }

    private Surface Reduce(Surface patch, int budget, CancellationToken cancellation, WorkBuffers? work,
        TileBuildProgress progress, int collapseWorkers, ComputeBackend backend)
    {
        // An unchanged tile needs neither a topology index nor locked vertices.
        if (patch.Faces.Count <= budget)
        {
            return patch;
        }

        progress.Report(new OperationProgress("Find tile boundaries", "Finding vertices that must remain fixed along tile boundaries…"));
        var locked = ArrayPool<bool>.Shared.Rent(patch.Vertices.Count);
        try
        {
            boundaries.Mark(patch, locked.AsSpan(0, patch.Vertices.Count), backend, cancellation, progress.Report);
            return simplifier.ReduceWithLockedVertices(patch, budget,
                new ArraySegment<bool>(locked, 0, patch.Vertices.Count), cancellation, work, progress.Report, collapseWorkers);
        }
        finally
        {
            ArrayPool<bool>.Shared.Return(locked);
        }
    }
}
