using Echo.Geometry;
using MathNet.Numerics.LinearAlgebra;
using MathNet.Numerics.LinearAlgebra.Double;

namespace Echo.Meshing.Repair;

internal static class CanopySurfaceFairing
{
    public static void Flatten(IReadOnlyDictionary<V3, CanopyVertexCell> grid, double cellSize, CancellationToken cancellation)
    {
        Span<V3> neighbours = stackalloc V3[125];
        Span<int> order = stackalloc int[3];
        foreach (var pair in grid)
        {
            cancellation.ThrowIfCancellationRequested();
            var cell = pair.Value;
            var origin = cell.OriginalPosition;
            var count = 0;
            for (var z = -2; z <= 2; z++)
            {
                for (var y = -2; y <= 2; y++)
                {
                    for (var x = -2; x <= 2; x++)
                    {
                        if (grid.TryGetValue(pair.Key + new V3(x, y, z), out var neighbour))
                        {
                            var offset = neighbour.OriginalPosition - origin;
                            if (offset.Length <= cellSize * 2)
                            {
                                neighbours[count++] = offset;
                            }
                        }
                    }
                }
            }

            if (count < 6)
            {
                continue;
            }

            // Fit the broad local canopy, using one vote per spatial cell so
            // dense leaves and duplicated photographs cannot dominate it.
            var centre = new V3();
            foreach (var point in neighbours[..count])
            {
                centre += point;
            }

            centre /= count;
            var covariance = DenseMatrix.Create(3, 3, 0);
            foreach (var point in neighbours[..count])
            {
                var delta = point - centre;
                covariance[0, 0] += delta.X * delta.X;
                covariance[0, 1] += delta.X * delta.Y;
                covariance[0, 2] += delta.X * delta.Z;
                covariance[1, 1] += delta.Y * delta.Y;
                covariance[1, 2] += delta.Y * delta.Z;
                covariance[2, 2] += delta.Z * delta.Z;
            }

            covariance[1, 0] = covariance[0, 1];
            covariance[2, 0] = covariance[0, 2];
            covariance[2, 1] = covariance[1, 2];
            var fit = covariance.Evd(Symmetricity.Symmetric);
            for (var index = 0; index < order.Length; index++)
            {
                var slot = index;
                while (slot > 0 && fit.EigenValues[order[slot - 1]].Real.CompareTo(fit.EigenValues[index].Real) > 0)
                {
                    order[slot] = order[slot - 1];
                    slot--;
                }

                order[slot] = index;
            }
            var middle = fit.EigenValues[order[1]].Real;
            var smallest = fit.EigenValues[order[0]].Real;
            if (middle <= cellSize * cellSize * 1e-6 || smallest > middle * .25)
            {
                // Keep isolated crowns and strongly curved junctions rather
                // than imposing an arbitrary plane on an isotropic point set.
                continue;
            }

            var normal = new V3(fit.EigenVectors[0, order[0]], fit.EigenVectors[1, order[0]], fit.EigenVectors[2, order[0]]).Unit;
            var distance = Math.Clamp(centre.Dot(normal), -cellSize * .5, cellSize * .5);
            cell.Approximate(origin + normal * distance);
        }
    }
}
