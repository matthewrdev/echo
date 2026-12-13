using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Meshing.Repair;

/// <summary>Flattens local canopy relief and consolidates nearby vegetation sheets, preserving material seams.</summary>
public static class SurfaceVegetationCanopy
{
    public static VegetationCanopyResult Rebuild(Surface surface, IReadOnlyList<bool> vegetation,
        double cellSize, CancellationToken cancellation, WorkBuffers? work = null, Action<OperationProgress>? progress = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (vegetation.Count != surface.Vertices.Count)
        {
            throw new ArgumentException("Vegetation labels must match the surface vertices.", nameof(vegetation));
        }

        if (!double.IsFinite(cellSize) || cellSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cellSize));
        }

        if (surface.Faces.Count == 0)
        {
            return new(surface, vegetation, 0, 0, 0);
        }

        var hasVegetation = false;
        for (var vertex = 0; vertex < vegetation.Count; vertex++)
        {
            if (vegetation[vertex])
            {
                hasVegetation = true;
                break;
            }
        }

        if (!hasVegetation)
        {
            return new(surface, vegetation, 0, 0, 0);
        }

        var clusters = new CanopyVertexClusters(surface, vegetation, cellSize, cancellation);
        if (!clusters.HasChanges)
        {
            return clusters.HasPhotographSeams
                ? Build(surface, clusters, null, cancellation, work)
                : new(surface, vegetation, 0, 0, clusters.RejectedCells);
        }

        // Rejections only restore original positions. Reuse one index and mask
        // every moving source face, including collapsed and discarded faces.
        using var indexWork = work?.CreateScope();
        using var original = new SurfaceTriangleIndex(surface, cancellation, indexWork);
        using var moving = new PooledBuffer<bool>(surface.Faces.Count);
        var kept = new List<int>();
        for (var attempt = 0; attempt < 8; attempt++)
        {
            cancellation.ThrowIfCancellationRequested();
            progress?.Invoke(new("Vegetation canopy", "Consolidating foliage and checking rock boundaries.", attempt, 8, "passes"));
            RetainedFaces(surface, clusters, moving.Span, kept, cancellation);
            CanopySheetConsolidation.Consolidate(surface, clusters, kept, cellSize, cancellation);
            using var scratch = work?.CreateScope();
            var rejected = CanopyMeshValidation.FindUnsafeVertices(surface, clusters, kept, original, moving.Span, cancellation, scratch);
            var before = clusters.RejectedCells;
            foreach (var vertex in rejected)
            {
                clusters.Reject(vertex);
            }

            if (before == clusters.RejectedCells)
            {
                return clusters.HasChanges || clusters.HasPhotographSeams
                    ? Build(surface, clusters, kept, cancellation, work, moving.Span)
                    : new(surface, vegetation, 0, 0, clusters.RejectedCells);
            }
        }

        // Retain exact seam welding even when approximation cannot converge.
        // It changes no positions and lets the subsequent vegetation decimator
        // operate across photograph seams without treating them as scan holes.
        clusters.RejectAll();
        return clusters.HasPhotographSeams
            ? Build(surface, clusters, null, cancellation, work)
            : new(surface, vegetation, 0, 0, clusters.RejectedCells);
    }

    private static void RetainedFaces(Surface surface, CanopyVertexClusters clusters, Span<bool> moving,
        List<int> result, CancellationToken cancellation)
    {
        var reader = new SurfaceGeometryReader(surface);
        result.Clear();
        var unique = new HashSet<SurfaceTriangleVertices>();
        using var batch = new PooledBuffer<SurfaceTriangleVertices>(4096);
        for (var start = 0; start < moving.Length;)
        {
            cancellation.ThrowIfCancellationRequested();
            var faces = batch.Span[..Math.Min(batch.Count, moving.Length - start)];
            reader.ReadFaces(start, faces);
            foreach (var face in faces)
            {
                var index = start++;
                moving[index] = clusters.Changed(face);
                if (!moving[index])
                {
                    continue;
                }

                var mapped = clusters.Map(face);
                var collapsed = mapped.A == mapped.B || mapped.B == mapped.C || mapped.C == mapped.A;
                if (collapsed)
                {
                    continue;
                }

                var low = Math.Min(mapped.A, Math.Min(mapped.B, mapped.C));
                var high = Math.Max(mapped.A, Math.Max(mapped.B, mapped.C));
                var middle = (int)((long)mapped.A + mapped.B + mapped.C - low - high);
                if (unique.Add(new(low, middle, high)))
                {
                    result.Add(index);
                }
            }
        }
    }

    private static VegetationCanopyResult Build(Surface source, CanopyVertexClusters clusters,
        IReadOnlyList<int>? kept, CancellationToken cancellation, WorkBuffers? work, ReadOnlySpan<bool> moving = default)
    {
        var output = work?.Surface() ?? new Surface();
        var reader = new SurfaceGeometryReader(source);
        var writer = new BufferedSurfaceGeometryWriter(output);
        var labels = new List<bool>();
        using var remapBuffer = new PooledBuffer<int>(source.Vertices.Count, -1);
        var remap = remapBuffer.Span;
        var assigned = source.SourceImages.Count == source.Faces.Count;
        // Merge retained moving faces with all fixed faces in original order.
        var selected = 0;
        for (var index = 0; index < source.Faces.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (kept != null && moving[index])
            {
                if (selected == kept.Count || kept[selected] != index)
                {
                    continue;
                }

                selected++;
            }

            var face = clusters.Map(reader.Face(index));
            for (var corner = 0; corner < 3; corner++)
            {
                var vertex = face[corner];
                if (remap[vertex] < 0)
                {
                    remap[vertex] = writer.AddVertex(clusters.Position(vertex));
                    labels.Add(clusters.IsVegetation(vertex));
                }
            }

            writer.AddFace(new(remap[face.A], remap[face.B], remap[face.C]));
            if (assigned)
            {
                // Moved canopy faces need fresh photographic visibility tests.
                output.SourceImages.Add(kept != null && moving[index] ? string.Empty : source.SourceImages[index]);
            }
        }

        writer.Flush();
        var merged = 0;
        for (var vertex = 0; vertex < source.Vertices.Count; vertex++)
        {
            if (clusters.Merged(vertex))
            {
                merged++;
            }
        }
        return new(output, labels, source.Faces.Count - output.Faces.Count, merged, clusters.RejectedCells);
    }
}
