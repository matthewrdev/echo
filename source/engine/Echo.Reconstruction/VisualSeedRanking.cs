using Echo.Geometry;
using Echo.Models;

namespace Echo.Reconstruction;

internal static class VisualSeedRanking
{
    public static IEnumerable<ImagePair> Rank(IEnumerable<ImagePair> verified, IReadOnlyDictionary<string, CameraPrior> priors)
    {
        // Only seed-quality links connect components. Weak coincidences across unrelated
        // captures must not let a small, high-resolution group consume every attempt.
        var candidates = verified.Where(pair => pair.Matches.Count >= 100).ToArray();
        var neighbours = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var pair in candidates)
        {
            Connect(neighbours, pair.A, pair.B);
            Connect(neighbours, pair.B, pair.A);
        }

        var sizes = new Dictionary<string, int>(StringComparer.Ordinal);
        var component = new List<string>();
        foreach (var start in neighbours.Keys)
        {
            if (!sizes.TryAdd(start, 0))
            {
                continue;
            }

            component.Clear();
            component.Add(start);
            for (var index = 0; index < component.Count; index++)
            {
                foreach (var next in neighbours[component[index]])
                {
                    if (sizes.TryAdd(next, 0))
                    {
                        component.Add(next);
                    }
                }
            }

            foreach (var id in component)
            {
                sizes[id] = component.Count;
            }
        }

        return candidates.OrderByDescending(pair => sizes[pair.A]).ThenByDescending(pair => SeedScore(pair, priors));
    }

    private static void Connect(Dictionary<string, List<string>> neighbours, string from, string to)
    {
        if (!neighbours.TryGetValue(from, out var adjacent))
        {
            adjacent = [];
            neighbours.Add(from, adjacent);
        }

        adjacent.Add(to);
    }

    private static double SeedScore(ImagePair pair, IReadOnlyDictionary<string, CameraPrior> priors)
    {
        var a = priors[pair.A].Position;
        var b = priors[pair.B].Position;
        // GPS is useful for preferring a baseline, but does not define the
        // camera poses or discard tracks before visual registration.
        var baseline = a == null || b == null ? 1 : Math.Min(20, CameraGeometry.ToLocal(a, b).Length);
        return pair.Matches.Count * baseline;
    }
}
