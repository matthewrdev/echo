using Echo.Meshing.Geometry;
using Echo.Models;

namespace Echo.Meshing.Repair;

public static class VegetationCanopyScale
{
    public static double Resolve(Surface surface, IReadOnlyList<bool> vegetation, double voxelSize,
        double multiplier, CancellationToken cancellation, int faceBudget = 0)
    {
        if (vegetation.Count != surface.Vertices.Count)
        {
            throw new ArgumentException("Vegetation labels must match the surface vertices.", nameof(vegetation));
        }

        if (!double.IsFinite(voxelSize) || voxelSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(voxelSize));
        }

        if (!double.IsFinite(multiplier) || multiplier <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(multiplier));
        }

        // Fusion voxels can be much smaller than the triangles surviving
        // completion and the global face budget. Sample that actual spacing so
        // the canopy control still coarsens an already simplified scan.
        var reader = new SurfaceGeometryReader(surface);
        var samples = new List<double>();
        double sampledArea = 0;
        var stride = (int)Math.Max(1, ((long)surface.Faces.Count + 4095) / 4096);
        for (var index = 0; index < surface.Faces.Count; index += stride)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = reader.Face(index);
            var plant = vegetation[face.A] && vegetation[face.B] && vegetation[face.C];
            if (!plant)
            {
                continue;
            }

            var a = reader.Vertex(face.A);
            var spacing = Math.Sqrt((reader.Vertex(face.B) - a).Cross(reader.Vertex(face.C) - a).Length);
            if (double.IsFinite(spacing) && spacing > 0)
            {
                samples.Add(spacing);
                sampledArea += spacing * spacing * .5;
            }
        }

        samples.Sort();
        var spacingMedian = samples.Count == 0 ? voxelSize : samples[samples.Count / 2];
        var size = Math.Max(voxelSize, spacingMedian) * multiplier;
        if (faceBudget > 0 && samples.Count > 0)
        {
            // Aim for at most a tenth of the shared triangle budget in foliage.
            // Boundary and topology protection may prevent reaching this target.
            var vegetationTarget = Math.Max(1, faceBudget / 10.0);
            var budgetSpacing = Math.Sqrt(2 * sampledArea * stride / vegetationTarget);
            size = Math.Max(size, budgetSpacing);
        }

        return size;
    }
}
