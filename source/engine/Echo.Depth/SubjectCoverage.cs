using Echo.Geometry;
using Echo.Models;

namespace Echo.Depth;

/// <summary>Identifies overlap between long-range observations and close camera pairs.</summary>
public sealed class SubjectCoverage
{
    private readonly Dictionary<V3, List<SubjectCamera>> cells = [];
    private readonly Dictionary<string, SubjectCamera> cameras = new(StringComparer.Ordinal);
    private readonly double radiusSquared;
    private readonly double inverseRadius;

    internal SubjectCoverage(ProjectData project, ReconstructionScene scene, double limit, double radius, CancellationToken cancellation)
    {
        Limit = limit;
        radiusSquared = radius * radius;
        inverseRadius = 1 / radius;
        var photos = project.Images.ToDictionary(photo => photo.Id, StringComparer.Ordinal);
        foreach (var pose in scene.Cameras)
        {
            cancellation.ThrowIfCancellationRequested();
            if (photos.TryGetValue(pose.ImageId, out var photo))
            {
                var camera = new SubjectCamera(photo, pose);
                cameras.Add(pose.ImageId, camera);
                Index(camera);
            }
        }
    }

    public double Limit
    {
        get;
    }

    internal DepthView View(DepthMap map) => cameras[map.ImageId].View(map);

    // Keep wide observations of plateaus, ground and flight ends. Only
    // prefer local measurements where a close pair frames the same point.
    internal bool NeedsWideViews(V3 point)
    {
        if (!cells.TryGetValue(Cell(point), out var candidates) || candidates.Count < 2)
        {
            return true;
        }

        var inFrame = 0;
        foreach (var camera in candidates)
        {
            var delta = point - camera.Centre;
            if (delta.Dot(delta) > radiusSquared)
            {
                continue;
            }

            if (camera.InFrame(point))
            {
                inFrame++;
                if (inFrame >= 2)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private V3 Cell(V3 point) => new(Math.Floor(point.X * inverseRadius),
        Math.Floor(point.Y * inverseRadius), Math.Floor(point.Z * inverseRadius));

    private void Index(SubjectCamera camera)
    {
        // Index the 27 potentially intersecting cells once per camera so a
        // remote sample only has to look up its own cell.
        var centre = Cell(camera.Centre);
        for (var z = -1; z <= 1; z++)
        {
            for (var y = -1; y <= 1; y++)
            {
                for (var x = -1; x <= 1; x++)
                {
                    var cell = centre + new V3(x, y, z);
                    if (!cells.TryGetValue(cell, out var list))
                    {
                        list = [];
                        cells.Add(cell, list);
                    }

                    list.Add(camera);
                }
            }
        }
    }
}
