using Echo.Models;

namespace Echo.Reconstruction;

// Construct once from the completed scene; concurrent candidate fits only read it.
internal sealed class CameraRegistrationIndex
{
    private readonly Dictionary<RegistrationObservationKey, double[]> landmarks = [];
    private readonly Dictionary<string, List<ImagePair>> pairsByCamera = new(StringComparer.Ordinal);

    public CameraRegistrationIndex(IReadOnlyList<ImagePair> pairs, IEnumerable<CloudPoint> points, CancellationToken cancellation)
    {
        foreach (var point in points)
        {
            cancellation.ThrowIfCancellationRequested();
            landmarks.TryAdd(RegistrationObservationKeys.Create(point.ImageA, point.PixelA), point.Position);
            landmarks.TryAdd(RegistrationObservationKeys.Create(point.ImageB, point.PixelB), point.Position);
        }

        foreach (var pair in pairs)
        {
            cancellation.ThrowIfCancellationRequested();
            AddPair(pair.A, pair);
            if (pair.B != pair.A)
            {
                AddPair(pair.B, pair);
            }
        }
    }

    public List<Observation> Collect(string imageId, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var observations = new List<Observation>();
        if (!pairsByCamera.TryGetValue(imageId, out var pairs))
        {
            return observations;
        }

        var seen = new HashSet<RegistrationObservationKey>();
        foreach (var pair in pairs)
        {
            cancellation.ThrowIfCancellationRequested();
            var ownA = pair.A == imageId;
            foreach (var match in pair.Matches)
            {
                var own = ownA ? match.A : match.B;
                var other = ownA ? match.B : match.A;
                var key = RegistrationObservationKeys.Create(ownA ? pair.B : pair.A, other);
                if (landmarks.TryGetValue(key, out var point) && seen.Add(RegistrationObservationKeys.Create(imageId, own)))
                {
                    observations.Add(new Observation { Pixel = own, Point = point });
                }
            }
        }

        return observations;
    }

    private void AddPair(string imageId, ImagePair pair)
    {
        if (!pairsByCamera.TryGetValue(imageId, out var pairs))
        {
            pairs = [];
            pairsByCamera.Add(imageId, pairs);
        }

        pairs.Add(pair);
    }
}
