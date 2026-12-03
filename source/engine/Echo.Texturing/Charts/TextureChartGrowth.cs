using Echo.Texturing.Layout;

namespace Echo.Texturing.Charts;

internal static class TextureChartGrowth
{
    public static int Limit(int solverFaces) => (int)Math.Max(solverFaces, Math.Min(8192L, solverFaces * 8L));

    public static List<TexturePatch> Grow(TextureChartGeometry geometry, List<TexturePatch> patches, int solverFaces,
        IReadOnlyList<int>? materials, CancellationToken cancellation, TextureChartDiagnostics diagnostics,
        bool compactAtlas, Action<string>? progress)
    {
        var limit = Limit(solverFaces);
        if (limit == solverFaces || patches.Count < 2)
        {
            return patches;
        }

        var owner = new int[geometry.Surface.Faces.Count];
        for (var index = 0; index < patches.Count; index++)
        {
            foreach (var face in patches[index].Faces)
            {
                owner[face] = index;
            }
        }

        var active = patches.Select(patch => (TexturePatch?)patch).ToArray();
        var versions = new int[patches.Count];
        var rejected = new HashSet<TextureChartMergeKey>();
        var neighbours = new Dictionary<int, double>();
        var workspace = new TextureChartMergeWorkspace();
        var merged = 0;
        const int maximumPasses = 8;
        for (var pass = 0; pass < maximumPasses; pass++)
        {
            var previous = merged;
            var order = Enumerable.Range(0, active.Length).Where(index => active[index] != null)
                .OrderByDescending(index => active[index]!.Faces.Count).ThenBy(index => index).ToArray();
            foreach (var index in order)
            {
                cancellation.ThrowIfCancellationRequested();
                var patch = active[index];
                if (patch == null)
                {
                    continue;
                }

                // At least one side of an oversized pair contains half the
                // solver budget. Small fragments need no separate growth scan.
                var eligible = patch.Faces.Count >= (solverFaces + 1L) / 2
                    && patch.Faces.Count < limit;
                if (!eligible)
                {
                    continue;
                }

                CollectGrowthNeighbours(geometry, patch, index, active, owner, materials,
                    solverFaces, limit, neighbours);

                foreach (var other in neighbours.OrderByDescending(entry => entry.Value).ThenBy(entry => entry.Key)
                    .Take(4).Select(entry => entry.Key))
                {
                    var key = index < other
                        ? new TextureChartMergeKey(index, versions[index], other, versions[other])
                        : new TextureChartMergeKey(other, versions[other], index, versions[index]);
                    if (!rejected.Add(key))
                    {
                        continue;
                    }

                    var union = TryGrowCharts(geometry, patch, active[other]!, cancellation,
                        compactAtlas, diagnostics, workspace);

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

            if (merged == previous)
            {
                break;
            }

            progress?.Invoke($"Growing validated UV charts: pass {pass + 1}/{maximumPasses}, {patches.Count - merged:N0} charts remaining.");
        }

        return active.Where(patch => patch != null).Select(patch => patch!).ToList();
    }

    private static void CollectGrowthNeighbours(TextureChartGeometry geometry, TexturePatch patch, int index,
        TexturePatch?[] active, int[] owner, IReadOnlyList<int>? materials, int solverFaces, int limit,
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
                var count = patch.Faces.Count + active[other]!.Faces.Count;
                var differentMaterial = materials != null && materials[face] != materials[adjacent];
                var candidate = !differentMaterial && count > solverFaces && count <= limit;
                if (candidate)
                {
                    var vertices = geometry.Surface.Faces[face];
                    var length = (geometry.Points[vertices[edge]] - geometry.Points[vertices[(edge + 1) % 3]]).Length;
                    neighbours[other] = neighbours.GetValueOrDefault(other) + length;
                }
            }
        }
    }

    private static TexturePatch? TryGrowCharts(TextureChartGeometry geometry, TexturePatch first,
        TexturePatch second, CancellationToken cancellation, bool compactAtlas,
        TextureChartDiagnostics diagnostics, TextureChartMergeWorkspace workspace)
    {
        var union = TextureChartStitcher.Join(geometry, first, second, cancellation,
            compactAtlas, diagnostics, "grow", workspace);
        if (union == null)
        {
            var faces = workspace.Faces;
            var chart = new TextureChartMesh(geometry, faces);
            var coordinates = TexturePlanarMap.Solve(chart, cancellation);
            // Curvature is accepted through measured stretch, not a
            // relaxed angle threshold. Oversized failures retain
            // the existing islands instead of a large sparse solve.
            if (TextureChartValidation.Accept(chart, coordinates, cancellation, compactAtlas,
                diagnostics, "grow", "planar"))
            {
                union = TextureChartPatch.Create(chart, faces, coordinates!);
            }
        }

        return union;
    }
}
