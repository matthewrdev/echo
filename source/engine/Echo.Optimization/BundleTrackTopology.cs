using System.Runtime.InteropServices;
using Echo.Models;

namespace Echo.Optimization;

internal static class BundleTrackTopology
{
    internal static List<Observation[]> Connect(IReadOnlyList<ImagePair> pairs, Dictionary<string, int> cameraLookup,
        List<Match>?[] verified, CancellationToken cancellation)
    {
        var links = new List<Link>(verified.Sum(matches => matches?.Count ?? 0));
        for (var index = 0; index < pairs.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (verified[index] is not { } matches)
            {
                continue;
            }

            var a = cameraLookup[pairs[index].A];
            var b = cameraLookup[pairs[index].B];
            foreach (var match in matches)
            {
                links.Add(new Link
                {
                    A = new Observation
                    {
                        Camera = a,
                        Pixel = match.A
                    },
                    B = new Observation
                    {
                        Camera = b,
                        Pixel = match.B
                    },
                    Score = match.Manual ? -1 : match.Score,
                    Ordinal = links.Count
                });
            }
        }

        var nodes = new List<Observation>();
        var parents = new List<int>();
        var sets = new List<TrackCameraSet?>();
        var lookup = new Dictionary<ObservationKey, int>();
        int Add(Observation observation)
        {
            var key = new ObservationKey(observation.Camera, (long)Math.Round(observation.Pixel[0] * 10), (long)Math.Round(observation.Pixel[1] * 10));
            ref var index = ref CollectionsMarshal.GetValueRefOrAddDefault(lookup, key, out var exists);
            if (exists)
            {
                return index;
            }

            index = nodes.Count;
            nodes.Add(observation);
            parents.Add(index);
            sets.Add(null);
            return index;
        }

        int Root(int i)
        {
            while (parents[i] != i)
            {
                parents[i] = parents[parents[i]];
                i = parents[i];
            }

            return i;
        }

        // The ordinal preserves the original stable OrderBy tie behavior.
        links.Sort((left, right) =>
        {
            var score = left.Score.CompareTo(right.Score);
            return score != 0 ? score : left.Ordinal.CompareTo(right.Ordinal);
        });
        foreach (var link in links)
        {
            var a = Root(Add(link.A));
            var b = Root(Add(link.B));
            var firstSet = sets[a];
            var secondSet = sets[b];
            var overlaps = firstSet == null
                ? secondSet?.Contains(nodes[a].Camera) ?? nodes[a].Camera == nodes[b].Camera
                : secondSet == null ? firstSet.Contains(nodes[b].Camera) : firstSet.Overlaps(secondSet);
            if (a == b || overlaps)
            {
                continue;
            }

            if ((sets[a]?.Count ?? 1) < (sets[b]?.Count ?? 1))
            {
                var swap = a;
                a = b;
                b = swap;
            }

            parents[b] = a;
            var combined = sets[a] ??= new TrackCameraSet(cameraLookup.Count, nodes[a].Camera);
            if (sets[b] is { } merged)
            {
                combined.MergeDisjoint(merged);
            }
            else
            {
                combined.AddDisjoint(nodes[b].Camera);
            }

            sets[b] = null;
        }

        // Assign groups on first encounter to preserve GroupBy order even when the root comes later.
        var counts = new int[nodes.Count];
        for (var i = 0; i < nodes.Count; i++)
        {
            counts[Root(i)]++;
        }

        var topology = new List<Observation[]>();
        var groups = new int[nodes.Count];
        for (var i = 0; i < nodes.Count; i++)
        {
            var root = Root(i);
            if (groups[root] == 0)
            {
                if (counts[root] < 3)
                {
                    continue;
                }

                topology.Add(new Observation[counts[root]]);
                groups[root] = topology.Count;
                counts[root] = 0;
            }

            topology[groups[root] - 1][counts[root]++] = nodes[i];
        }

        return topology;
    }
}
