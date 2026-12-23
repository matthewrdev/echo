using System.Diagnostics;
using Echo.Compute;
using Echo.Models;
using Echo.Telemetry;
using Echo.Texturing.Layout;

namespace Echo.Texturing.Charts;

internal static class TextureChartJointMerger
{
    public static List<TexturePatch> Merge(TextureChartGeometry geometry, List<TexturePatch> patches,
        IReadOnlyList<int>? materials, CancellationToken cancellation, TextureChartDiagnostics diagnostics,
        bool compactAtlas, Action<string>? progress, IComputeService? compute = null,
        ComputeBackend backend = ComputeBackend.Auto, IPerformanceTrace? trace = null, double[]? detail = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (patches.Count < 2)
        {
            return patches;
        }

        var active = patches.Select(patch => (TexturePatch?)patch).ToArray();
        var owner = new int[geometry.Surface.Faces.Count];
        for (var index = 0; index < patches.Count; index++)
        {
            foreach (var face in patches[index].Faces)
            {
                cancellation.ThrowIfCancellationRequested();
                owner[face] = index;
            }
        }

        var scratch = new TextureLinearSystem(0);
        var priorities = detail == null ? null : patches.Select(p => p.Faces.Average(i => detail[i])).ToArray();
        var versions = new int[patches.Count];
        var rejected = new HashSet<TextureChartMergeKey>();
        var visits = 0L;
        var attempts = 0;
        var merged = 0;
        var solveTicks = 0L;
        // Limit each solve and total candidate visits independently of the
        // initial region setting. Failed joins retain the original maps.
        var budget = geometry.Surface.Faces.Count * 20L;
        const int maximumFaces = 8192;
        const int maximumPasses = 6;
        for (var pass = 0; pass < maximumPasses && visits < budget; pass++)
        {
            var pairs = Boundaries(geometry, owner, materials, cancellation);
            var touched = new HashSet<int>();
            var previous = merged;
            foreach (var pair in pairs.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key))
            {
                cancellation.ThrowIfCancellationRequested();
                var first = (int)(pair.Key >> 32);
                var second = (int)pair.Key;
                if (touched.Contains(first) || touched.Contains(second))
                {
                    continue;
                }

                var faces = active[first]!.Faces.Count + active[second]!.Faces.Count;
                if (faces > maximumFaces || faces > budget - visits)
                {
                    continue;
                }

                // Only consolidate neighbouring charts with comparable
                // photographic needs. A successful union shares one scale.
                if (priorities != null && Math.Abs(priorities[first] - priorities[second]) > .45)
                {
                    continue;
                }

                var key = new TextureChartMergeKey(first, versions[first], second, versions[second]);
                if (!rejected.Add(key))
                {
                    continue;
                }

                visits += faces;
                attempts++;
                var started = Stopwatch.GetTimestamp();
                var union = TextureChartJointSolver.Join(geometry, active[first]!, active[second]!, scratch,
                    compactAtlas, diagnostics, cancellation, compute, backend);
                solveTicks += Stopwatch.GetTimestamp() - started;
                if (union == null)
                {
                    continue;
                }

                if (priorities != null)
                {
                    priorities[first] = union.Faces.Average(i => detail![i]);
                }

                active[first] = union;
                active[second] = null;
                touched.Add(first);
                touched.Add(second);
                versions[first]++;
                foreach (var face in union.Faces)
                {
                    cancellation.ThrowIfCancellationRequested();
                    owner[face] = first;
                }

                merged++;
            }

            progress?.Invoke($"Jointly solving UV boundaries: pass {pass + 1}/{maximumPasses}, {patches.Count - merged:N0} charts remaining.");
            if (previous == merged)
            {
                break;
            }
        }

        trace?.Measurement("Joint texture chart merges", merged, "charts");
        trace?.Measurement("Rejected joint texture chart merges", attempts - merged, "charts");
        trace?.Measurement("Joint texture chart face visits", visits, "faces");
        trace?.Measurement("Joint texture chart solve time", Stopwatch.GetElapsedTime(0, solveTicks).TotalMilliseconds, "ms");
        return active.Where(patch => patch != null).Select(patch => patch!).ToList();
    }

    private static Dictionary<long, double> Boundaries(TextureChartGeometry geometry, int[] owner,
        IReadOnlyList<int>? materials, CancellationToken cancellation)
    {
        var pairs = new Dictionary<long, double>();
        var blocked = new HashSet<long>();
        for (var face = 0; face < owner.Length; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var edge = 0; edge < 3; edge++)
            {
                var adjacent = geometry.Neighbours[face * 3 + edge];
                if (adjacent <= face || owner[adjacent] == owner[face])
                {
                    continue;
                }

                var first = Math.Min(owner[face], owner[adjacent]);
                var second = Math.Max(owner[face], owner[adjacent]);
                var key = ((long)first << 32) | (uint)second;
                if (materials != null && materials[face] != materials[adjacent])
                {
                    // One conflicting shared edge blocks the whole pair: all
                    // shared boundaries will be identified in the joint solve.
                    blocked.Add(key);
                    pairs.Remove(key);
                    continue;
                }

                if (blocked.Contains(key))
                {
                    continue;
                }

                var vertices = geometry.Surface.Faces[face];
                var length = (geometry.Points[vertices[edge]] - geometry.Points[vertices[(edge + 1) % 3]]).Length;
                pairs[key] = pairs.GetValueOrDefault(key) + length;
            }
        }

        return pairs;
    }
}
