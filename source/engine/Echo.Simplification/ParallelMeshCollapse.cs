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
        int regionCount, int workers, IReadOnlyList<bool>? lockedVertices = null)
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
            return source;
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
            return simplifier.ReduceCore(source, target, cancellation, detailTolerance, tolerances, work, progress);
        }

        using var regions = new PooledBuffer<CollapseRegion>(regionCount);
        for (var index = 0; index < regionCount; index++)
        {
            regions[index] = new CollapseRegion(scratch?.CreateScope(), tolerances != null);
        }

        using var ownerBuffer = scratch == null ? new PooledBuffer<int>(source.Vertices.Count, -1) : null;
        IList<int> owners = scratch?.Filled(source.Vertices.Count, -1, new IntRecordCodec(), cancellation)
            ?? ownerBuffer!;
        IList<int> boundaryFaces = scratch?.List(new IntRecordCodec()) ?? new List<int>();
        using var interiorMinimum = new PooledBuffer<double>(regionCount);
        using var interiorMaximum = new PooledBuffer<double>(regionCount);
        for (var index = 0; index < regionCount; index++)
        {
            interiorMinimum[index] = origin + extent * index / regionCount;
            interiorMaximum[index] = origin + extent * (index + 1) / regionCount;
        }
        var indexed = 0;
        foreach (var face in SimplificationGeometry.Faces(source))
        {
            cancellation.ThrowIfCancellationRequested();
            var centre = (Coordinate(positions[face[0]], longest) + Coordinate(positions[face[1]], longest) + Coordinate(positions[face[2]], longest)) / 3;
            var region = Math.Clamp((int)((centre - origin) / extent * regionCount), 0, regionCount - 1);
            regions[region].Faces.Add(face);
            var regionMinimum = origin + extent * region / regionCount;
            var regionMaximum = origin + extent * (region + 1) / regionCount;
            var crossesPartition = false;
            var faceMinimum = double.PositiveInfinity;
            var faceMaximum = double.NegativeInfinity;
            for (var corner = 0; corner < 3; corner++)
            {
                var vertex = face[corner];
                var coordinate = Coordinate(positions[vertex], longest);
                faceMinimum = Math.Min(faceMinimum, coordinate);
                faceMaximum = Math.Max(faceMaximum, coordinate);
                crossesPartition |= coordinate < regionMinimum || coordinate > regionMaximum;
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
                    var low = origin + extent * other / regionCount;
                    var high = origin + extent * (other + 1) / regionCount;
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

        var maximumWorkers = Math.Min(workers, regionCount);
        var availableMemory = scratch?.AvailableMemoryBytes
            ?? Math.Max(0, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes - GC.GetTotalMemory(false));
        using var estimates = new PooledBuffer<long>(regionCount);
        for (var index = 0; index < regionCount; index++)
        {
            var region = regions[index];
            estimates[index] = CollapseWorkerPlanning.EstimateMemory(region.Faces.Count, region.Vertices.Count);
        }

        workers = CollapseWorkerPlanning.Workers(estimates.Span, maximumWorkers, availableMemory);

        var updates = new ParallelCollapseProgress(regionCount, workers, progress);
        progress?.Invoke(new OperationProgress("Parallel edge collapse", $"Simplifying {regionCount} independent regions with {workers} CPU workers…", 0, null, "candidates"));
        using var schedule = new PooledBuffer<int>(regionCount);
        for (var index = 0; index < regionCount; index++)
        {
            var slot = index;
            while (slot > 0 && regions[schedule[slot - 1]].Faces.Count < regions[index].Faces.Count)
            {
                schedule[slot] = schedule[slot - 1];
                slot--;
            }

            schedule[slot] = index;
        }

        Parallel.For(0, regionCount, new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = workers }, scheduled =>
        {
            var index = schedule[scheduled];
            ReduceRegion(index, false, update => updates.Report(index, update));
            updates.Complete();
        });

        using var conflicts = new PooledBuffer<bool>(regionCount);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var retry = attempt != 0;
            using var joinWork = scratch?.CreateScope();
            var joined = new JoinedMesh(regions, source.Vertices.Count, tolerances != null, lockedVertices,
                joinWork, cancellation, progress, retry ? default : conflicts.Span);
            if (joined.Intersects)
            {
                joinWork?.Dispose();
                if (retry || !CanRetry(regions, conflicts.Span, source.Faces.Count))
                {
                    break;
                }

                for (var index = 0; index < regionCount; index++)
                {
                    if (!conflicts[index])
                    {
                        regions[index].ReleaseInputGeometry();
                    }
                }

                for (var index = 0; index < regionCount; index++)
                {
                    if (conflicts[index])
                    {
                        progress?.Invoke(new OperationProgress("Verify mesh regions",
                            $"Retrying region {index + 1} with a protected boundary ({regions[index].Faces.Count:N0} triangles)…"));
                        ReduceRegion(index, true, progress);
                        regions[index].ReleaseInputGeometry();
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

            if (!retry)
            {
                return Finish(joined, work, null);
            }

            // Only publish a recovered mesh after checking every edited face
            // against the full result, including within-region pairs.
            IList<bool> preserved = joinWork?.List(new BoolRecordCodec()) ?? new List<bool>();
            var recovered = Finish(joined, joinWork, preserved);
            progress?.Invoke(new OperationProgress("Verify mesh regions", "Validating all edited faces after regional recovery…"));
            if (!RegionCollisionValidation.HasEditedIntersections(recovered, (IReadOnlyList<bool>)preserved, cancellation, joinWork))
            {
                return SimplificationGeometry.Copy(recovered, work, cancellation);
            }

            break;
        }

        progress?.Invoke(new OperationProgress("Verify mesh regions", "Retrying intersecting regions with a shared collision index…"));
        regions.Span.Clear();
        scratch?.Dispose();
        return simplifier.ReduceCore(source, target, cancellation, detailTolerance, tolerances, work, progress,
            lockedVertices: lockedVertices);

        Surface Finish(JoinedMesh joined, WorkBuffers? output, IList<bool>? preserved)
        {
            var finished = joined.Surface.Faces.Count <= target && detailTolerance == 0 && joined.Tolerances == null;
            if (finished && preserved == null)
            {
                return SimplificationGeometry.Copy(joined.Surface, output, cancellation);
            }

            IList<int> outputVertices = scratch?.List(new IntRecordCodec()) ?? new List<int>();
            return simplifier.ReduceCore(joined.Surface, target, cancellation, detailTolerance, joined.Tolerances,
                output, progress, lockedVertices: joined.Locked, outputVertices: outputVertices,
                initialVertices: joined.States, outputUnchangedFaces: preserved, inputUnchangedFaces: preserved == null ? null : joined.Unchanged);
        }

        void ReduceRegion(int index, bool retry, Action<OperationProgress>? report)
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
            var constraint = new CollapseRegionConstraint(longest,
                origin + extent * index / regionCount,
                origin + extent * (index + 1) / regionCount,
                interiorMinimum[index], interiorMaximum[index], boundary);
            if (retry)
            {
                region.PrepareRetry(constraint, cancellation);
            }

            region.Reduced = simplifier.ReduceCore(region.Surface, faceTarget, cancellation, detailTolerance,
                (IReadOnlyList<double>?)region.Tolerances, region.Work, report,
                (IReadOnlyList<bool>)region.Locked, region.OutputVertices, region.OutputTolerances, outputStates: region.OutputStates,
                regionConstraint: constraint, outputUnchangedFaces: region.UnchangedFaces);
        }
    }

    private static bool CanRetry(IReadOnlyList<CollapseRegion> regions, ReadOnlySpan<bool> conflicts, int totalFaces)
    {
        long affected = 0;
        for (var index = 0; index < regions.Count; index++)
        {
            if (conflicts[index])
            {
                affected += regions[index].Faces.Count;
            }
        }

        // Limit speculative work by input size, not slab count. The remaining
        // global simplification and verification must still fit the run budget.
        return affected > 0 && affected * 2 <= totalFaces;
    }

    private static double Coordinate(V3 position, int axis) => axis == 0 ? position.X : axis == 1 ? position.Y : position.Z;
}
