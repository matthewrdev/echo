using Echo.Geometry;
using Echo.Models;
using MathNet.Numerics.LinearAlgebra.Double;

namespace Echo.Mobile;

// A bounded planar fit for a visual capture aid, independent of reconstruction artifacts.
public static class MobileGhostAlignment
{
    public static MobileGuidanceWarp? Estimate(IReadOnlyList<Match> matches, int sourceWidth, int sourceHeight,
        int targetWidth, int targetHeight, Random random, CancellationToken cancellation)
    {
        var invalidDimensions = sourceWidth < 1 || sourceHeight < 1 || targetWidth < 1 || targetHeight < 1;
        if (invalidDimensions || matches.Count < 24)
        {
            return null;
        }

        var normalized = matches.Select(match => new Match
        {
            A = [match.A[0] / sourceWidth, match.A[1] / sourceHeight],
            B = [match.B[0] / targetWidth, match.B[1] / targetHeight]
        }).ToList();
        var sample = new Match[4];
        List<Match> best = [];
        for (var iteration = 0; iteration < 128; iteration++)
        {
            cancellation.ThrowIfCancellationRequested();
            RandomSampleSelector.Select<Match>(normalized, random, sample);
            var matrix = Fit(sample);
            if (matrix == null)
            {
                continue;
            }

            var inliers = normalized.Where(match => Error(matrix, match, targetWidth, targetHeight) <= 2).ToList();
            if (inliers.Count > best.Count)
            {
                best = inliers;
            }
        }

        var enoughSupport = best.Count >= 24 && best.Count >= normalized.Count * 0.75;
        if (!enoughSupport || Coverage(best, source: true) < 4 || Coverage(best, source: false) < 4)
        {
            return null;
        }

        var refined = Fit(best);
        if (refined == null || !ValidCorners(refined))
        {
            return null;
        }

        var errors = best.Select(match => Error(refined, match, targetWidth, targetHeight)).Order().ToList();
        if (errors[errors.Count * 9 / 10] > 2)
        {
            return null;
        }

        return new MobileGuidanceWarp { Matrix = refined, InlierCount = best.Count, MedianErrorPixels = errors[errors.Count / 2] };
    }

    private static double[]? Fit(IReadOnlyList<Match> matches)
    {
        var system = DenseMatrix.Create(matches.Count * 2, 8, 0);
        var values = DenseVector.Create(matches.Count * 2, 0);
        for (var index = 0; index < matches.Count; index++)
        {
            var x = matches[index].A[0];
            var y = matches[index].A[1];
            var u = matches[index].B[0];
            var v = matches[index].B[1];
            var row = index * 2;
            system[row, 0] = x;
            system[row, 1] = y;
            system[row, 2] = 1;
            system[row, 6] = -u * x;
            system[row, 7] = -u * y;
            values[row] = u;
            system[row + 1, 3] = x;
            system[row + 1, 4] = y;
            system[row + 1, 5] = 1;
            system[row + 1, 6] = -v * x;
            system[row + 1, 7] = -v * y;
            values[row + 1] = v;
        }

        var decomposition = system.QR();
        if (!decomposition.IsFullRank)
        {
            return null;
        }

        var result = decomposition.Solve(values).ToArray().Append(1.0).ToArray();
        return result.All(double.IsFinite) ? result : null;
    }

    private static MobileGuidancePoint? Project(double[] matrix, double x, double y)
    {
        var divisor = matrix[6] * x + matrix[7] * y + 1;
        if (!double.IsFinite(divisor) || divisor < 0.1)
        {
            return null;
        }

        return new MobileGuidancePoint((matrix[0] * x + matrix[1] * y + matrix[2]) / divisor,
            (matrix[3] * x + matrix[4] * y + matrix[5]) / divisor);
    }

    private static double Error(double[] matrix, Match match, int width, int height)
    {
        var projected = Project(matrix, match.A[0], match.A[1]);
        return projected == null ? double.PositiveInfinity : Math.Sqrt(
            Math.Pow((projected.X - match.B[0]) * width, 2) + Math.Pow((projected.Y - match.B[1]) * height, 2));
    }

    private static bool ValidCorners(double[] matrix)
    {
        var corners = new[] { Project(matrix, 0, 0), Project(matrix, 1, 0), Project(matrix, 1, 1), Project(matrix, 0, 1) };
        if (corners.Any(point => point == null || OutsideBounds(point)))
        {
            return false;
        }

        var area = 0.0;
        for (var index = 0; index < 4; index++)
        {
            var a = corners[index]!;
            var b = corners[(index + 1) % 4]!;
            var c = corners[(index + 2) % 4]!;
            var cross = (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);
            if (cross <= 0)
            {
                return false;
            }

            area += a.X * b.Y - b.X * a.Y;
        }

        return area is >= 0.2 and <= 8;
    }

    private static bool OutsideBounds(MobileGuidancePoint point)
    {
        return Math.Abs(point.X) > 3 || Math.Abs(point.Y) > 3;
    }

    private static int Coverage(IEnumerable<Match> matches, bool source)
    {
        return matches.Select(match => source ? match.A : match.B)
            .Select(point => Math.Clamp((int)(point[0] * 3), 0, 2) + 3 * Math.Clamp((int)(point[1] * 3), 0, 2)).Distinct().Count();
    }
}
