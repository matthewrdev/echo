using System.Numerics;
using Echo.Models;

namespace Echo.Depth;

/// <summary>Protect measured foreground at a sky boundary only in the views that observed it.</summary>
public sealed class SkyObservationIndex
{
    private readonly Dictionary<string, List<Vector2>> observations = new(StringComparer.Ordinal);

    public SkyObservationIndex(ReconstructionScene scene, CancellationToken cancellation)
    {
        var cameras = scene.Cameras.ToDictionary(camera => camera.ImageId, StringComparer.Ordinal);
        foreach (var camera in scene.Cameras)
        {
            observations.Add(camera.ImageId, []);
        }

        foreach (var point in scene.Points)
        {
            cancellation.ThrowIfCancellationRequested();
            var accurate = point.Error is >= 0 and <= 1.5 && point.Position.Length == 3;
            if (!accurate || !DepthRangeEstimator.HasReliableTriangulation(point, cameras))
            {
                continue;
            }

            // Both measurements must exist. Projecting into other views could
            // mistakenly protect an occluded feature or the far side of a cliff.
            if (point.PixelA.Length == 2 && point.PixelB.Length == 2)
            {
                observations[point.ImageA].Add(new Vector2((float)point.PixelA[0], (float)point.PixelA[1]));
                observations[point.ImageB].Add(new Vector2((float)point.PixelB[0], (float)point.PixelB[1]));
            }
        }
    }

    public SemanticMap Protect(Photo photo, SemanticMap map, CancellationToken cancellation, out int protectedCells)
    {
        protectedCells = 0;
        cancellation.ThrowIfCancellationRequested();
        if (photo.Id != map.ImageId)
        {
            throw new ArgumentException("The sky mask must belong to the observed camera.", nameof(map));
        }

        if (!observations.TryGetValue(photo.Id, out var pixels) || pixels.Count < 2)
        {
            return map;
        }

        var observed = new HashSet<int>();
        foreach (var pixel in pixels)
        {
            cancellation.ThrowIfCancellationRequested();
            var insideX = pixel.X >= 0 && pixel.X < photo.Width;
            var insideY = pixel.Y >= 0 && pixel.Y < photo.Height;
            if (insideX && insideY)
            {
                var x = Math.Min((int)(pixel.X / photo.Width * map.Width), map.Width - 1);
                var y = Math.Min((int)(pixel.Y / photo.Height * map.Height), map.Height - 1);
                observed.Add(y * map.Width + x);
            }
        }

        byte[]? guarded = null;
        foreach (var index in observed)
        {
            cancellation.ThrowIfCancellationRequested();
            // Keep confident sky (at least 95%) even if a match falls just
            // beyond a silhouette. Only resolve ambiguous boundary samples.
            if (map.SkySamples[index] is >= 204 and < 243 && HasForegroundNeighbour(map, observed, index))
            {
                // Keep the learned probabilities in the shared photo cache.
                // Cap just this cell below the common depth and texture threshold.
                guarded ??= map.SkySamples.ToArray();
                guarded[index] = 203;
                protectedCells++;
            }
        }

        return guarded == null ? map : new SemanticMap
        {
            ImageId = map.ImageId,
            Width = map.Width,
            Height = map.Height,
            Sky = guarded,
            Rock = map.Rock,
            Vegetation = map.Vegetation
        };
    }

    private bool HasForegroundNeighbour(SemanticMap map, HashSet<int> observed, int index)
    {
        // Require a distinct, measured foreground cell. Never grow a hole
        // through uniform sky from a lone match or from an earlier correction.
        var x = index % map.Width;
        var y = index / map.Width;
        for (var row = Math.Max(0, y - 2); row <= Math.Min(map.Height - 1, y + 2); row++)
        {
            for (var column = Math.Max(0, x - 2); column <= Math.Min(map.Width - 1, x + 2); column++)
            {
                var other = row * map.Width + column;
                if (map.SkySamples[other] < 204 && observed.Contains(other))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
