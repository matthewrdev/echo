using System.Diagnostics;
using Echo.Compute;
using Echo.Models;
using Echo.Texturing.Layout;
using Echo.Telemetry;

namespace Echo.Texturing.Charts;

internal static class TextureChartMerger
{
    public static List<TexturePatch> Merge(TextureChartGeometry geometry, List<TexturePatch> patches, int maximumFaces,
        IReadOnlyList<int>? materials, CancellationToken cancellation, Action<string>? progress, IComputeService? compute = null,
        ComputeBackend backend = ComputeBackend.Auto, IPerformanceTrace? trace = null, bool compactAtlas = false, TextureChartDiagnostics? diagnostics = null)
    {
        var owner = new int[geometry.Surface.Faces.Count];
        for (var index = 0; index < patches.Count; index++)
        {
            foreach (var face in patches[index].Faces)
            {
                owner[face] = index;
            }
        }

        var versions = new int[patches.Count];
        var rejected = new HashSet<TextureChartMergeKey>();
        var active = patches.Select(patch => (TexturePatch?)patch).ToArray();
        var workspace = new TextureChartMergeWorkspace();
        var merged = 0;
        var attempts = 0;
        var solveTicks = 0L;
        var neighbours = new Dictionary<int, double>();
        var scratch = new TextureLinearSystem(0);
        const int maximumPasses = 16;
        for (var pass = 0; pass < maximumPasses; pass++)
        {
            var previous = merged;
            var order = Enumerable.Range(0, active.Length).Where(index => active[index] != null)
                .OrderBy(index => active[index]!.Faces.Count).ToArray();
            foreach (var index in order)
            {
                cancellation.ThrowIfCancellationRequested();
                var patch = active[index];
                if (patch == null || patch.Faces.Count >= maximumFaces)
                {
                    continue;
                }

                CollectMergeNeighbours(geometry, patch, index, active, owner, materials,
                    maximumFaces, neighbours);

                var neighbourLimit = patch.Faces.Count <= 16 ? neighbours.Count : 4;
                foreach (var other in neighbours.OrderByDescending(entry => entry.Value).ThenBy(entry => entry.Key).Take(neighbourLimit).Select(entry => entry.Key))
                {
                    var key = index < other
                        ? new TextureChartMergeKey(index, versions[index], other, versions[other])
                        : new TextureChartMergeKey(other, versions[other], index, versions[index]);
                    if (!rejected.Add(key))
                    {
                        continue;
                    }

                    attempts++;
                    var started = Stopwatch.GetTimestamp();
                    var union = TryMergeCharts(geometry, patch, active[other]!, cancellation,
                        compactAtlas, diagnostics, workspace, compute, backend, scratch);

                    solveTicks += Stopwatch.GetTimestamp() - started;
                    if (union == null)
                    {
                        continue;
                    }

                    workspace.Release(patch, active[other]!);
                    active[index] = union;
                    active[other] = null;
                    versions[index]++;
                    foreach (var face in union.Faces)
                    {
                        owner[face] = index;
                    }

                    merged++;
                    break;
                }
            }

            progress?.Invoke($"Merging compatible UV charts: pass {pass + 1}/{maximumPasses}, {patches.Count - merged:N0} charts remaining.");
            if (merged == previous)
            {
                break;
            }
        }

        trace?.Measurement("Rejected texture chart merges", attempts - merged, "charts");
        trace?.Measurement("Texture chart merge solve time", Stopwatch.GetElapsedTime(0, solveTicks).TotalMilliseconds, "ms");
        return active.Where(patch => patch != null).Select(patch => patch!).ToList();
    }

    private static void CollectMergeNeighbours(TextureChartGeometry geometry, TexturePatch patch, int index,
        TexturePatch?[] active, int[] owner, IReadOnlyList<int>? materials, int maximumFaces,
        Dictionary<int, double> neighbours)
    {
        neighbours.Clear();
        foreach (var face in patch.Faces)
        {
            for (var edge = 0; edge < 3; edge++)
            {
                var adjacent = geometry.Neighbours[face * 3 + edge];
                if (adjacent < 0 || owner[adjacent] == index)
                {
                    continue;
                }

                var other = owner[adjacent];
                var differentMaterial = materials != null && materials[face] != materials[adjacent];
                if (!differentMaterial && patch.Faces.Count + active[other]!.Faces.Count <= maximumFaces)
                {
                    var vertices = geometry.Surface.Faces[face];
                    var length = (geometry.Points[vertices[edge]] - geometry.Points[vertices[(edge + 1) % 3]]).Length;
                    neighbours[other] = neighbours.GetValueOrDefault(other) + length;
                }
            }
        }
    }

    private static TexturePatch? TryMergeCharts(TextureChartGeometry geometry, TexturePatch first,
        TexturePatch second, CancellationToken cancellation, bool compactAtlas, TextureChartDiagnostics? diagnostics,
        TextureChartMergeWorkspace workspace, IComputeService? compute, ComputeBackend backend, TextureLinearSystem scratch)
    {
        var union = TextureChartStitcher.Join(geometry, first, second, cancellation,
            compactAtlas, diagnostics, "merge", workspace);
        if (union == null)
        {
            var faces = workspace.Faces;
            var chart = new TextureChartMesh(geometry, faces);
            var solution = TextureChartParameterizer.Solve(chart, cancellation, compute, backend, scratch,
                compactAtlas, diagnostics, "merge", harmonic: faces.Count <= 64);
            if (solution.Accepted)
            {
                union = TextureChartPatch.Create(solution.Chart, faces, solution.Coordinates!);
            }
        }

        return union;
    }
}
