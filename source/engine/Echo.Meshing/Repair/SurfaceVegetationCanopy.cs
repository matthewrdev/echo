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

        if (surface.Faces.Count == 0 || !vegetation.Any(value => value))
        {
            return new(surface, vegetation, 0, 0, 0);
        }

        var clusters = new CanopyVertexClusters(surface, vegetation, cellSize, cancellation);
        if (!clusters.HasChanges)
        {
            return clusters.HasPhotographSeams
                ? Build(surface, clusters, Enumerable.Range(0, surface.Faces.Count).ToArray(), cancellation, work)
                : new(surface, vegetation, 0, 0, clusters.RejectedCells);
        }

        for (var attempt = 0; attempt < 8; attempt++)
        {
            cancellation.ThrowIfCancellationRequested();
            progress?.Invoke(new("Vegetation canopy", "Consolidating foliage and checking rock boundaries.", attempt, 8, "passes"));
            var kept = RetainedFaces(surface, clusters, cancellation);
            kept = CanopySheetConsolidation.Consolidate(surface, clusters, kept, cellSize, cancellation);
            using var scratch = work?.CreateScope();
            var rejected = CanopyMeshValidation.FindUnsafeVertices(surface, clusters, kept, cancellation, scratch);
            var before = clusters.RejectedCells;
            foreach (var vertex in rejected)
            {
                clusters.Reject(vertex);
            }

            if (before == clusters.RejectedCells)
            {
                return clusters.HasChanges || clusters.HasPhotographSeams
                    ? Build(surface, clusters, kept, cancellation, work)
                    : new(surface, vegetation, 0, 0, clusters.RejectedCells);
            }
        }

        // Retain exact seam welding even when approximation cannot converge.
        // It changes no positions and lets the subsequent vegetation decimator
        // operate across photograph seams without treating them as scan holes.
        clusters.RejectAll();
        return clusters.HasPhotographSeams
            ? Build(surface, clusters, Enumerable.Range(0, surface.Faces.Count).ToArray(), cancellation, work)
            : new(surface, vegetation, 0, 0, clusters.RejectedCells);
    }

    private static List<int> RetainedFaces(Surface surface, CanopyVertexClusters clusters, CancellationToken cancellation)
    {
        var reader = new SurfaceGeometryReader(surface);
        var result = new List<int>();
        var unique = new HashSet<SurfaceTriangleVertices>();
        for (var index = 0; index < surface.Faces.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = reader.Face(index);
            var mapped = clusters.Map(face);
            if (!clusters.Changed(face))
            {
                result.Add(index);
                continue;
            }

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

        return result;
    }

    private static VegetationCanopyResult Build(Surface source, CanopyVertexClusters clusters,
        IReadOnlyList<int> kept, CancellationToken cancellation, WorkBuffers? work)
    {
        var output = work?.Surface() ?? new Surface();
        var reader = new SurfaceGeometryReader(source);
        var writer = new SurfaceGeometryWriter(output);
        var labels = new List<bool>();
        var remap = new Dictionary<int, int>();
        var assigned = source.SourceImages.Count == source.Faces.Count;
        foreach (var index in kept)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = clusters.Map(reader.Face(index));
            for (var corner = 0; corner < 3; corner++)
            {
                var vertex = face[corner];
                if (remap.TryAdd(vertex, output.Vertices.Count))
                {
                    writer.AddVertex(clusters.Position(vertex));
                    labels.Add(clusters.IsVegetation(vertex));
                }
            }

            writer.AddFace(new(remap[face.A], remap[face.B], remap[face.C]));
            if (assigned)
            {
                // Moved canopy faces need fresh photographic visibility tests.
                output.SourceImages.Add(clusters.Changed(reader.Face(index)) ? string.Empty : source.SourceImages[index]);
            }
        }

        var merged = Enumerable.Range(0, source.Vertices.Count).Count(clusters.Merged);
        return new(output, labels, source.Faces.Count - output.Faces.Count, merged, clusters.RejectedCells);
    }
}
