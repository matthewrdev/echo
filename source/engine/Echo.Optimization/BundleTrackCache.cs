using Echo.Models;

namespace Echo.Optimization;

/// <summary>Connectivity for consecutive solves in one reconstruction. Geometry is always recomputed.</summary>
public sealed class BundleTrackCache
{
    private string[] images = [];
    private List<Match>?[] verified = [];
    private List<Observation[]>? groups;

    internal List<Observation[]>? Find(Photo[] photos, List<Match>?[] matches)
    {
        // Each inlier list is issued by the fingerprint-checked bundle verifier.
        // A changed pair, threshold or eligibility invalidates the corresponding slot.
        if (!verified.AsSpan().SequenceEqual(matches) || !images.SequenceEqual(photos.Select(photo => photo.Id)))
        {
            return null;
        }

        return groups;
    }

    internal void Store(Photo[] photos, List<Match>?[] matches, List<Observation[]> topology)
    {
        images = photos.Select(photo => photo.Id).ToArray();
        verified = matches;
        groups = topology;
    }
}
