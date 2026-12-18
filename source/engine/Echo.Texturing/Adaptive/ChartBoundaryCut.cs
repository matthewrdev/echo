using Echo.Meshing.Photographs;

namespace Echo.Texturing.Adaptive;

// Keep centres, radii and inertia fixed for both sweeps. Only the membership
// of the two adjacent regions changes during a cut.
internal sealed class ChartBoundaryCut
{
    private readonly ChartSurface surface;
    private readonly ChartCurvature curvature;
    private readonly ChartRegion[] regions;
    private readonly int[] original;
    private readonly int[] labels;
    private readonly int[] local;
    private int[] faces = [];
    private bool[] changed = [];

    public ChartBoundaryCut(ChartSurface surface, ChartCurvature curvature, int[] initial)
    {
        this.surface = surface;
        this.curvature = curvature;
        original = initial;
        labels = (int[])initial.Clone();
        var members = Enumerable.Range(0, initial.Max() + 1).Select(_ => new List<int>()).ToArray();
        for (var face = 0; face < labels.Length; face++)
        {
            members[labels[face]].Add(face);
        }

        regions = Array.ConvertAll(members, group => new ChartRegion(group, surface, curvature));
        local = new int[labels.Length];
    }

    public int[] Refine(CancellationToken cancellation)
    {
        BinaryCut? cut = null;
        for (var pass = 0; pass < 2; pass++)
        {
            foreach (var pair in Boundaries(cancellation))
            {
                cancellation.ThrowIfCancellationRequested();
                var first = regions[pair.First].Members;
                var second = regions[pair.Second].Members;
                if (first.Count < 8 || second.Count < 8)
                {
                    continue;
                }

                var count = first.Count + second.Count;
                if (cut == null || count > faces.Length)
                {
                    // Membership can shift after each cut. Grow to fit the
                    // active pair and reuse the workspace across both sweeps.
                    var capacity = Math.Min(labels.Length, Math.Max(count, faces.Length * 2));
                    faces = new int[capacity];
                    changed = new bool[capacity];
                    cut = new BinaryCut(capacity, arcCapacity: checked(5 * capacity));
                }

                first.CopyTo(faces);
                second.CopyTo(faces, first.Count);
                if (!Solve(cut, pair, count, cancellation))
                {
                    continue;
                }

                first.Clear();
                second.Clear();
                for (var index = 0; index < count; index++)
                {
                    var face = faces[index];
                    labels[face] = changed[index] ? pair.Second : pair.First;
                    regions[labels[face]].Members.Add(face);
                }
            }
        }

        AbsorbFragments(cancellation);
        return labels;
    }

    private IEnumerable<ChartPair> Boundaries(CancellationToken cancellation)
    {
        var scores = new Dictionary<ChartPair, double>();
        for (var edge = 0; edge < surface.Neighbours.Length; edge++)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = edge / 3;
            var other = surface.Neighbours[edge];
            if (other <= face || labels[face] == labels[other])
            {
                continue;
            }

            var a = labels[face];
            var b = labels[other];
            var key = a < b ? new ChartPair(a, b) : new ChartPair(b, a);
            scores[key] = scores.GetValueOrDefault(key) + curvature.Strength[edge];
        }

        return scores.OrderByDescending(item => item.Value).ThenBy(item => item.Key.First)
            .ThenBy(item => item.Key.Second).Select(item => item.Key);
    }

    private bool Solve(BinaryCut cut, ChartPair pair, int count, CancellationToken cancellation)
    {
        cut.Reset(count);
        var adjacent = false;
        for (var index = 0; index < count; index++)
        {
            var face = faces[index];
            local[face] = index;
            var point = surface.Centres[face];
            var direction = curvature.Normals[face];
            var a = regions[pair.First].Cost(point, direction, original[face] == pair.First);
            var b = regions[pair.Second].Cost(point, direction, original[face] == pair.Second);
            cut.Unary(index, 0, Math.Round(220 * Math.Sqrt(surface.Areas[face]) * (b - a)));
        }

        for (var index = 0; index < count; index++)
        {
            var face = faces[index];
            for (var edge = face * 3; edge < face * 3 + 3; edge++)
            {
                var other = surface.Neighbours[edge];
                if (other <= face)
                {
                    continue;
                }

                if (labels[other] == pair.First || labels[other] == pair.Second)
                {
                    adjacent |= labels[other] != labels[face];
                    var weight = curvature.Strength[edge];
                    cut.Pair(index, local[other], weight, weight);
                }
            }
        }

        if (!adjacent)
        {
            return false;
        }

        cut.Solve(changed, cancellation);
        var size = changed.AsSpan(0, count).Count(true);
        return size >= 5 && count - size >= 5;
    }

    private void AbsorbFragments(CancellationToken cancellation)
    {
        var sizes = new int[labels.Length];
        var scores = new Dictionary<int, double>();
        for (var pass = 0; pass <= 4; pass++)
        {
            var components = surface.Components(labels, cancellation);
            Array.Clear(sizes);
            for (var face = 0; face < labels.Length; face++)
            {
                labels[face] = components.Find(face);
                sizes[labels[face]]++;
            }

            if (pass == 4)
            {
                break;
            }

            var moved = false;
            var small = Enumerable.Range(0, labels.Length).Where(face => sizes[labels[face]] < 16)
                .GroupBy(face => labels[face]);
            foreach (var group in small)
            {
                cancellation.ThrowIfCancellationRequested();
                scores.Clear();
                foreach (var face in group)
                {
                    for (var edge = face * 3; edge < face * 3 + 3; edge++)
                    {
                        var other = surface.Neighbours[edge];
                        if (other >= 0 && labels[other] != group.Key)
                        {
                            var id = labels[other];
                            scores[id] = scores.GetValueOrDefault(id) + curvature.Strength[edge];
                        }
                    }
                }

                if (scores.Count == 0)
                {
                    continue;
                }

                var target = scores.OrderByDescending(item => item.Value).ThenBy(item => item.Key).First().Key;
                if (sizes[target] > sizes[group.Key])
                {
                    foreach (var face in group)
                    {
                        labels[face] = target;
                    }

                    moved = true;
                }
            }

            if (!moved)
            {
                break;
            }
        }
    }
}
