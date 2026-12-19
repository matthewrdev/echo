using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Simplification;

internal static class ParallelMeshCollapse
{
    public static Surface Reduce(EdgeCollapse simplifier, Surface source, int target, CancellationToken cancellation,
        double detailTolerance, IReadOnlyList<double>? tolerances, WorkBuffers? work, Action<OperationProgress>? progress,
        int regionCount, int workers, IReadOnlyList<bool>? lockedVertices = null, Echo.Resources.ResourceSession? resources = null)
    {
        return TryReduce(simplifier, source, target, cancellation, detailTolerance, tolerances, work, progress,
            regionCount, workers, lockedVertices, resources, null) ?? throw new InvalidOperationException("Initial reduction failed.");
    }

    internal static Surface? TryFinish(EdgeCollapse simplifier, JoinedMesh input, int target, CancellationToken cancellation,
        double detailTolerance, WorkBuffers? work, Action<OperationProgress>? progress, int regionCount, int workers,
        Echo.Resources.ResourceSession? resources)
    {
        progress?.Invoke(new OperationProgress("Finish mesh regions", $"Releasing old seams across {regionCount} shifted regions…"));
        return TryReduce(simplifier, input.Surface, target, cancellation, detailTolerance, input.Tolerances, work, progress,
            regionCount, workers, input.Locked, resources, input);
    }

    private static Surface? TryReduce(EdgeCollapse simplifier, Surface source, int target, CancellationToken cancellation,
        double detailTolerance, IReadOnlyList<double>? tolerances, WorkBuffers? work, Action<OperationProgress>? progress,
        int regionCount, int workers, IReadOnlyList<bool>? lockedVertices, Echo.Resources.ResourceSession? resources, JoinedMesh? inherited)
    {
        cancellation.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfLessThan(regionCount, 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(workers, 1);
        if (!double.IsFinite(detailTolerance) || detailTolerance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(detailTolerance));
        }

        if (tolerances != null)
        {
            if (tolerances.Count != source.Vertices.Count)
            {
                throw new ArgumentException("Expected one tolerance per source vertex.", nameof(tolerances));
            }

            for (var index = 0; index < tolerances.Count; index++)
            {
                var tolerance = tolerances[index];
                if (!double.IsFinite(tolerance) || tolerance < 0)
                {
                    throw new ArgumentException("Expected finite nonnegative tolerances.", nameof(tolerances));
                }
            }
        }

        var targetAlreadyMet = source.Faces.Count <= target && detailTolerance == 0 && tolerances == null;
        if (targetAlreadyMet || source.Vertices.Count == 0)
        {
            return inherited == null ? source : null;
        }

        using var scratch = work?.CreateScope(preferResident: true);
        progress?.Invoke(new OperationProgress("Partition mesh", "Preparing independent regions with fixed shared boundaries…", 0, source.Faces.Count, "triangles"));
        IList<V3> positions = scratch?.List(new PositionRecordCodec()) ?? new List<V3>(source.Vertices.Count);
        Span<double> minimum = stackalloc double[3];
        Span<double> maximum = stackalloc double[3];
        minimum.Fill(double.PositiveInfinity);
        maximum.Fill(double.NegativeInfinity);
        foreach (var position in SimplificationGeometry.Vertices(source))
        {
            cancellation.ThrowIfCancellationRequested();
            positions.Add(position);
            for (var axis = 0; axis < 3; axis++)
            {
                minimum[axis] = Math.Min(minimum[axis], Coordinate(position, axis));
                maximum[axis] = Math.Max(maximum[axis], Coordinate(position, axis));
            }
        }

        var longest = 0;
        for (var axis = 1; axis < 3; axis++)
        {
            if (maximum[axis] - minimum[axis] > maximum[longest] - minimum[longest])
            {
                longest = axis;
            }
        }

        var origin = minimum[longest];
        var extent = maximum[longest] - origin;
        if (!double.IsFinite(extent) || extent <= 0)
        {
            return inherited == null
                ? simplifier.ReduceCore(source, target, cancellation, detailTolerance, tolerances, work, progress, lockedVertices)
                : null;
        }

        using var cuts = new PooledBuffer<double>(regionCount + 1);
        var partitionAxis = CollapsePartitions.Plan(positions, longest, minimum, maximum, cuts.Span, cancellation);
        if (inherited != null)
        {
            // Keep the cut order and shift through the previous seam. The
            // choice must be independent of memory pressure and worker count.
            for (var index = 1; index < regionCount; index++)
            {
                cuts[index] += (cuts[index + 1] - cuts[index]) / 3;
            }
        }

        using var regions = new PooledBuffer<CollapseRegion>(regionCount);
        for (var index = 0; index < regionCount; index++)
        {
            regions[index] = new CollapseRegion(scratch?.CreateScope(), tolerances != null, inherited != null);
        }

        using var ownerBuffer = scratch == null ? new PooledBuffer<int>(source.Vertices.Count, -1) : null;
        IList<int> owners = scratch?.Filled(source.Vertices.Count, -1, new IntRecordCodec(), cancellation)
            ?? ownerBuffer!;
        IList<int> boundaryFaces = scratch?.List(new IntRecordCodec()) ?? new List<int>();
        using var interiorMinimum = new PooledBuffer<double>(regionCount);
        using var interiorMaximum = new PooledBuffer<double>(regionCount);
        for (var index = 0; index < regionCount; index++)
        {
            interiorMinimum[index] = cuts[index];
            interiorMaximum[index] = cuts[index + 1];
        }
        var indexed = 0;
        foreach (var face in SimplificationGeometry.Faces(source))
        {
            cancellation.ThrowIfCancellationRequested();
            var a = Coordinate(positions[face.A], partitionAxis);
            var b = Coordinate(positions[face.B], partitionAxis);
            var c = Coordinate(positions[face.C], partitionAxis);
            var centre = (a + b + c) / 3;
            var cut = cuts.Span[1..regionCount].BinarySearch(centre);
            var region = cut < 0 ? ~cut : cut + 1;
            regions[region].Faces.Add(face);
            regions[region].InputUnchanged?.Add(inherited!.Unchanged[indexed]);
            var regionMinimum = cuts[region];
            var regionMaximum = cuts[region + 1];
            var faceMinimum = Math.Min(Math.Min(a, b), c);
            var faceMaximum = Math.Max(Math.Max(a, b), c);
            var crossesPartition = faceMinimum < regionMinimum || faceMaximum > regionMaximum;

            for (var corner = 0; corner < 3; corner++)
            {
                var vertex = face[corner];
                var owner = owners[vertex];
                owners[vertex] = owner == -1 ? region : owner == region ? owner : -2;
            }

            if (crossesPartition)
            {
                boundaryFaces.Add(indexed);
                for (var corner = 0; corner < 3; corner++)
                {
                    owners[face[corner]] = -2;
                }

                // Faces in the interior band cannot reach a fixed crossing
                // triangle, so workers can omit that shared-index query.
                for (var other = 0; other < regionCount; other++)
                {
                    var low = cuts[other];
                    var high = cuts[other + 1];
                    if (faceMinimum <= low && faceMaximum >= low)
                    {
                        interiorMinimum[other] = Math.Max(interiorMinimum[other], faceMaximum);
                    }

                    if (faceMinimum <= high && faceMaximum >= high)
                    {
                        interiorMaximum[other] = Math.Min(interiorMaximum[other], faceMinimum);
                    }
                }
            }

            if (++indexed % 65536 == 0)
            {
                progress?.Invoke(new OperationProgress("Partition mesh", $"Assigned {indexed:N0} triangles to independent regions.", indexed, source.Faces.Count, "triangles"));
            }
        }

        using var localIndexBuffer = scratch == null ? new PooledBuffer<int>(source.Vertices.Count, -1) : null;
        IList<int> localIndices = scratch?.Filled(source.Vertices.Count, -1, new IntRecordCodec(), cancellation)
            ?? localIndexBuffer!;
        for (var regionIndex = 0; regionIndex < regionCount; regionIndex++)
        {
            var region = regions[regionIndex];
            for (var index = 0; index < region.Faces.Count; index++)
            {
                cancellation.ThrowIfCancellationRequested();
                var face = region.Faces[index];
                region.Faces[index] = new FaceVertices(LocalVertex(face.A), LocalVertex(face.B), LocalVertex(face.C));
            }

            foreach (var original in region.OriginalVertices)
            {
                localIndices[original] = -1;
            }

            int LocalVertex(int original)
            {
                var local = localIndices[original];
                if (local < 0)
                {
                    local = region.Vertices.Count;
                    localIndices[original] = local;
                    region.Vertices.Add(positions[original]);
                    region.OriginalVertices.Add(original);
                    region.Locked.Add(owners[original] == -2 || lockedVertices?[original] == true);
                    region.Tolerances?.Add(tolerances![original]);
                }

                return local;
            }
        }

        (positions as IDisposable)?.Dispose();
        (owners as IDisposable)?.Dispose();
        (localIndices as IDisposable)?.Dispose();

        // Crossing triangles remain fixed. Every worker sees them, including
        // faces owned by adjacent regions. Other faces cannot leave their slab.
        using var boundarySource = new BoundaryTriangleSource(new SurfaceCollapseTriangleSource(source), boundaryFaces, cancellation, scratch);
        using var boundary = new MutableTriangleIndex(boundarySource, cancellation, scratch);

        resources ??= work?.Resources;
        // Paged region scratch is charged to the cache by WorkBuffers.
        // Reserve CPU lanes here, then schedule variable-size regions within that pool.
        // The shifted pass runs inside the original worker lease.
        using var admission = inherited != null ? null : resources?.TryAcquire(new Echo.Resources.ResourceRequest("Simplification", regionCount, 0, workers), cancellation);
        var maximumWorkers = admission?.Allocation.Workers ?? (resources == null || inherited != null ? Math.Min(workers, regionCount) : 1);
        var availableMemory = scratch?.AvailableMemoryBytes ?? resources?.AvailableBytes
            ?? Echo.Resources.ResourceSizing.AvailableHostBytes();
        using var estimates = new PooledBuffer<long>(regionCount);
        for (var index = 0; index < regionCount; index++)
        {
            var region = regions[index];
            estimates[index] = CollapseWorkerPlanning.EstimateMemory(region.Faces.Count, region.Vertices.Count);
        }

        if (progress != null)
        {
            var largest = 0;
            for (var index = 0; index < regionCount; index++)
            {
                largest = Math.Max(largest, regions[index].Faces.Count);
            }

            progress(new OperationProgress("Region layout",
                $"Split along {"XYZ"[partitionAxis]} into {regionCount} regions. Largest {largest:N0} faces, {boundaryFaces.Count:N0} crossing faces."));
        }

        workers = CollapseWorkerPlanning.Workers(estimates.Span, maximumWorkers, availableMemory, progress);

        var updates = new ParallelCollapseProgress(regionCount, progress);
        using var schedule = new PooledBuffer<int>(regionCount);
        for (var index = 0; index < regionCount; index++)
        {
            schedule[index] = index;
        }

        SortBySize(schedule.Span, estimates.Span);

        void ReduceScheduledRegion(int index)
        {
            updates.Start();
            ReduceRegion(index, false, update => updates.Report(index, update));
            updates.Complete();
        }

        if (workers == maximumWorkers)
        {
            var parallel = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = workers };
            // Claim one region at a time so a worker never holds a private tail
            // of expensive slabs while other workers have run out of work.
            var next = -1;
            Parallel.For(0, workers, parallel, _ =>
            {
                int slot;
                while ((slot = Interlocked.Increment(ref next)) < regionCount)
                {
                    cancellation.ThrowIfCancellationRequested();
                    ReduceScheduledRegion(schedule[slot]);
                }
            });
        }
        else
        {
            CollapseRegionScheduler.Run(schedule, estimates, maximumWorkers, availableMemory, cancellation, ReduceScheduledRegion);
        }

        using var conflicts = new PooledBuffer<bool>(regionCount);
        using var restored = new PooledBuffer<bool>(regionCount);
        var seams = new SeamConflicts[regionCount];
        for (var index = 0; index < regionCount; index++)
        {
            seams[index] = new SeamConflicts();
        }

        var localRetry = false;
        var fallback = "Edited faces intersected after the global finishing pass.";
        for (var attempt = 0; ; attempt++)
        {
            var retry = attempt != 0;
            using var joinWork = scratch?.CreateScope();
            var joined = new JoinedMesh(regions, source.Vertices.Count, tolerances != null, lockedVertices,
                joinWork, cancellation, progress, conflicts.Span, retry || inherited != null ? null : seams, inherited != null);
            if (joined.Intersects)
            {
                if (inherited != null)
                {
                    return null;
                }

                joinWork?.Dispose();
                if (!retry)
                {
                    localRetry = seams.Any(seam => seam.IsLocal);
                    RetryConflicts();
                    continue;
                }

                if (localRetry)
                {
                    localRetry = false;
                    RetryConflicts();
                    continue;
                }

                // A restored slab can expose another edited neighbour. Each
                // iteration restores at least one slab or terminates.
                var recoverable = false;
                var changed = false;
                for (var index = 0; index < regionCount; index++)
                {
                    if (!restored[index] && regions[index].Faces.Count > 0)
                    {
                        recoverable |= !conflicts[index];
                        changed |= conflicts[index];
                    }
                }

                if (!changed || !recoverable)
                {
                    fallback = "No independent reduction survived boundary recovery.";
                    break;
                }

                for (var index = 0; index < regionCount; index++)
                {
                    if (conflicts[index] && !restored[index])
                    {
                        progress?.Invoke(new OperationProgress("Verify mesh regions",
                            $"Restoring original faces in region {index + 1} after a protected boundary conflict."));
                        regions[index].RestoreOriginal(simplifier, cancellation);
                        restored[index] = true;
                    }
                }

                continue;
            }

            boundary.Dispose();
            boundarySource.Dispose();
            (boundaryFaces as IDisposable)?.Dispose();
            for (var index = 0; index < regionCount; index++)
            {
                regions[index].Work?.Dispose();
            }

            regions.Span.Clear();

            // A restored slab can bring millions of unprocessed faces back
            // into the serial finish. Repartition once, retaining accumulated
            // error and edit history. Reject the entire sweep on conflict.
            var shiftedRegions = CollapsePartitions.RegionCount(joined.Surface.Faces.Count);
            var detailLimited = detailTolerance > 0 || joined.Tolerances != null;
            var substantialWork = restored.Span.Contains(true) || (!detailLimited && joined.Surface.Faces.Count > 2L * target);
            var canShift = inherited == null && shiftedRegions >= 2;
            if (canShift && substantialWork)
            {
                var shifted = TryFinish(simplifier, joined, target, cancellation, detailTolerance, work, progress,
                    shiftedRegions, maximumWorkers, resources);
                if (shifted != null)
                {
                    return shifted;
                }

                progress?.Invoke(new OperationProgress("Finish mesh regions", "Shifted regions conflicted. Finishing the previous join."));
            }

            if (!retry && inherited == null)
            {
                return Finish(joined, null);
            }

            // Only publish a recovered mesh after checking every edited face
            // against the full result, including within-region pairs.
            var validation = new RecoveryValidation(joined.Unchanged, maximumWorkers);
            var recovered = Finish(joined, validation);
            if (!validation.Intersects)
            {
                return recovered;
            }

            break;
        }

        if (inherited != null)
        {
            return null;
        }

        progress?.Invoke(new OperationProgress("Verify mesh regions", $"{fallback} Retrying the original surface with a shared collision index…"));
        regions.Span.Clear();
        scratch?.Dispose();
        return simplifier.ReduceCore(source, target, cancellation, detailTolerance, tolerances, work, progress,
            lockedVertices: lockedVertices);

        void RetryConflicts()
        {
            using var pending = new PooledBuffer<int>(conflicts.Span.Count(true));
            var slot = 0;
            for (var index = 0; index < regionCount; index++)
            {
                if (conflicts[index])
                {
                    var action = localRetry && seams[index].IsLocal ? "Retrying region" : "Widening protection in region";
                    progress?.Invoke(new OperationProgress("Verify mesh regions",
                        $"{action} {index + 1} with a protected boundary ({regions[index].Faces.Count:N0} triangles)…"));
                    pending[slot++] = index;
                }
            }

            SortBySize(pending.Span, estimates.Span);
            var available = scratch?.AvailableMemoryBytes ?? resources?.AvailableBytes
                ?? Echo.Resources.ResourceSizing.AvailableHostBytes();
            var recovery = new ParallelCollapseProgress(pending.Count, progress);
            CollapseRegionScheduler.Run(pending, estimates, maximumWorkers, available, cancellation, index =>
            {
                recovery.Start();
                var position = conflicts.Span[..index].Count(true);
                ReduceRegion(index, true, update => recovery.Report(position, update), localRetry ? seams[index] : null);
                recovery.Complete();
            });
        }

        Surface Finish(JoinedMesh joined, RecoveryValidation? validation)
        {
            var finished = joined.Surface.Faces.Count <= target && detailTolerance == 0 && joined.Tolerances == null;
            if (finished && validation == null)
            {
                return SimplificationGeometry.Copy(joined.Surface, work, cancellation);
            }

            progress?.Invoke(new OperationProgress("Finish mesh regions",
                $"Applying the global detail and face limits to {joined.Surface.Faces.Count:N0} joined triangles (target {target:N0})."));
            return simplifier.ReduceCore(joined.Surface, target, cancellation, detailTolerance, joined.Tolerances,
                work, progress, lockedVertices: joined.Locked,
                initialVertices: joined.States, validation: validation);
        }

        void ReduceRegion(int index, bool retry, Action<OperationProgress>? report, SeamConflicts? seam = null)
        {
            var region = regions[index];
            // Error-limited local passes must not spend an equal face quota on
            // flat and detailed regions. The global pass assigns the final
            // ceiling after all regions have removed their redundant geometry.
            var hasDetailLimit = detailTolerance > 0 || tolerances != null;
            var retainedForGlobalPass = lockedVertices == null
                ? Math.Max(target, source.Faces.Count / 2)
                : (int)Math.Min(source.Faces.Count, Math.Max(4L, target * 2L));
            var regionalTarget = hasDetailLimit ? source.Faces.Count : retainedForGlobalPass;
            var faceTarget = Math.Max(4, (int)Math.Ceiling(regionalTarget * (double)region.Faces.Count / source.Faces.Count));
            var constraint = new CollapseRegionConstraint(partitionAxis,
                cuts[index],
                cuts[index + 1],
                interiorMinimum[index], interiorMaximum[index], boundary);
            if (retry)
            {
                region.PrepareRetry(constraint, cancellation, seam);
            }

            var initial = inherited == null ? null :
                new RecordListView<int, Vertex>(region.OriginalVertices, original => inherited.States[original]);
            region.Reduced = simplifier.ReduceCore(region.Surface, faceTarget, cancellation, detailTolerance,
                (IReadOnlyList<double>?)region.Tolerances, region.Work, report,
                (IReadOnlyList<bool>)region.Locked, new CollapseOutput
                {
                    Vertices = region.OutputVertices,
                    Tolerances = region.OutputTolerances,
                    States = region.OutputStates,
                    UnchangedFaces = region.UnchangedFaces
                }, regionConstraint: constraint,
                initialVertices: initial, inputUnchangedFaces: (IReadOnlyList<bool>?)region.InputUnchanged);
        }
    }

    private static void SortBySize(Span<int> schedule, ReadOnlySpan<long> estimates)
    {
        for (var index = 1; index < schedule.Length; index++)
        {
            var region = schedule[index];
            var slot = index;
            while (slot > 0 && estimates[schedule[slot - 1]] < estimates[region])
            {
                schedule[slot] = schedule[slot - 1];
                slot--;
            }

            schedule[slot] = region;
        }
    }

    private static double Coordinate(V3 position, int axis) => axis == 0 ? position.X : axis == 1 ? position.Y : position.Z;
}
