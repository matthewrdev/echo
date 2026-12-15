using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Simplification;

internal static class RegionCollisionValidation
{
    public static bool HasIntersections(Surface surface, IReadOnlyList<CollapseRegionBounds> regions,
        CancellationToken cancellation, WorkBuffers? work, Action<OperationProgress>? progress,
        IReadOnlyList<bool>? unchangedFaces = null, Span<bool> conflicts = default, SeamConflicts[]? seams = null)
    {
        if (unchangedFaces != null && unchangedFaces.Count != surface.Faces.Count)
        {
            throw new ArgumentException("Expected one preservation flag per joined face.", nameof(unchangedFaces));
        }

        if (!conflicts.IsEmpty && conflicts.Length != regions.Count)
        {
            throw new ArgumentException("Expected one conflict flag per region.", nameof(conflicts));
        }

        if (seams != null && seams.Length != regions.Count)
        {
            throw new ArgumentException("Expected one witness collection per region.", nameof(seams));
        }

        conflicts.Clear();
        var source = new SurfaceCollapseTriangleSource(surface);
        var excluded = new HashSet<int>();
        for (var first = 0; first < regions.Count; first++)
        {
            for (var second = first + 1; second < regions.Count; second++)
            {
                cancellation.ThrowIfCancellationRequested();
                var a = regions[first];
                var b = regions[second];
                var minimum = new V3(Math.Max(a.Minimum.X, b.Minimum.X), Math.Max(a.Minimum.Y, b.Minimum.Y), Math.Max(a.Minimum.Z, b.Minimum.Z));
                var maximum = new V3(Math.Min(a.Maximum.X, b.Maximum.X), Math.Min(a.Maximum.Y, b.Maximum.Y), Math.Min(a.Maximum.Z, b.Maximum.Z));
                var empty = a.Count == 0 || b.Count == 0;
                var separated = minimum.X > maximum.X + 1e-8 || minimum.Y > maximum.Y + 1e-8 || minimum.Z > maximum.Z + 1e-8;
                if (empty || separated)
                {
                    continue;
                }

                progress?.Invoke(new OperationProgress("Verify mesh regions", $"Checking the boundary between regions {first + 1} and {second + 1}…"));
                var firstRegion = new RegionTriangleSource(source, a, minimum, maximum);
                using var index = new MutableTriangleIndex(firstRegion, cancellation, work);
                var preserved = new HashSet<int>();
                if (unchangedFaces != null)
                {
                    for (var face = 0; face < firstRegion.Count; face++)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (unchangedFaces[a.Start + face] && firstRegion.Read(face).HasValue)
                        {
                            preserved.Add(face);
                        }
                    }
                }

                var reported = false;
                var other = new RegionTriangleSource(source, b, minimum, maximum);
                for (var face = 0; face < other.Count; face++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    // An unchanged pair has exactly the same geometry as the input.
                    // Retrying the whole source cannot repair that existing contact.
                    // Any pair containing an edited face still receives the full check.
                    var unchanged = unchangedFaces?[b.Start + face] == true;
                    var firstPending = seams == null && !conflicts.IsEmpty && conflicts[first];
                    if (firstPending && (conflicts[second] || unchanged))
                    {
                        continue;
                    }

                    if (other.Read(face) is not { } triangle)
                    {
                        continue;
                    }

                    // Prefer an edited witness. A preserved witness only
                    // implicates the other slab, and only if that face moved.
                    var hit = index.IntersectingFace(triangle, preserved);
                    var editedFirst = hit >= 0;
                    var checkPreserved = !unchanged && preserved.Count != 0;
                    if (!editedFirst && (!checkPreserved || !index.Intersects(triangle, excluded)))
                    {
                        continue;
                    }

                    if (conflicts.IsEmpty)
                    {
                        return true;
                    }

                    if (editedFirst)
                    {
                        conflicts[first] = true;
                        seams?[first].Record(firstRegion.Read(hit)!.Value);
                    }

                    if (!unchanged)
                    {
                        conflicts[second] = true;
                        seams?[second].Record(triangle);
                    }

                    if (!reported)
                    {
                        progress?.Invoke(new OperationProgress("Verify mesh regions",
                            $"Intersection between regions {first + 1} and {second + 1} at joined face {b.Start + face}."));
                        reported = true;
                    }

                    var bothPending = conflicts[first] && conflicts[second];
                    if (bothPending && (seams == null || (!seams[first].IsLocal && !seams[second].IsLocal)))
                    {
                        break;
                    }
                }
            }
        }

        return conflicts.Contains(true);
    }

    public static bool HasEditedIntersections(Surface surface, IReadOnlyList<bool> unchanged,
        CancellationToken cancellation, WorkBuffers? work, int workers = 1)
    {
        if (unchanged.Count != surface.Faces.Count)
        {
            throw new ArgumentException("Expected one preservation flag per face.", nameof(unchanged));
        }

        var source = new SurfaceCollapseTriangleSource(surface);
        // The tree is immutable for this entire pass. Use Morton ordering for
        // large complete surfaces. Queries share no mutable traversal state.
        using var index = new MutableTriangleIndex(source, cancellation, work, null, source.Count >= 65536);
        return AnyIntersection(source.Count, workers, cancellation, face => !unchanged[face] && index.IntersectsFace(face));
    }

    internal static bool AnyIntersection(int count, int workers, CancellationToken cancellation, Func<int, bool> intersects)
    {
        const int blockSize = 4096;
        var blocks = (count + blockSize - 1L) / blockSize;
        var options = new ParallelOptions
        {
            CancellationToken = cancellation,
            MaxDegreeOfParallelism = Math.Max(1, workers)
        };
        var result = Parallel.For(0, (int)blocks, options, (block, state) =>
        {
            var start = block * blockSize;
            var end = start + Math.Min(blockSize, count - start);
            for (var face = start; face < end && !state.IsStopped; face++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (intersects(face))
                {
                    state.Stop();
                }
            }
        });
        return !result.IsCompleted;
    }
}
