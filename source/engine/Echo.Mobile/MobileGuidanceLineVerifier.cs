using Echo.Models;

namespace Echo.Mobile;

public static class MobileGuidanceLineVerifier
{
    public static List<MobileGuidanceLine> Verify(IReadOnlyList<LineMatch> matches, MobileGuidanceWarp? warp,
        int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
    {
        List<MobileGuidanceLine> result = [];
        if (warp == null || warp.Matrix.Length != 9)
        {
            return result;
        }

        foreach (var match in matches.OrderBy(match => match.Score))
        {
            var first = Project(match.StartA, warp.Matrix, sourceWidth, sourceHeight, targetWidth, targetHeight);
            var last = Project(match.EndA, warp.Matrix, sourceWidth, sourceHeight, targetWidth, targetHeight);
            if (first == null || last == null)
            {
                continue;
            }

            var dx = match.EndB[0] - match.StartB[0];
            var dy = match.EndB[1] - match.StartB[1];
            var length = Math.Sqrt(dx * dx + dy * dy);
            var ax = last.X - first.X;
            var ay = last.Y - first.Y;
            var projectedLength = Math.Sqrt(ax * ax + ay * ay);
            if (length < 8 || projectedLength < 8)
            {
                continue;
            }

            var direction = Math.Abs((dx * ax + dy * ay) / (length * projectedLength));
            var firstDistance = Math.Abs(dx * (first.Y - match.StartB[1]) - dy * (first.X - match.StartB[0])) / length;
            var lastDistance = Math.Abs(dx * (last.Y - match.StartB[1]) - dy * (last.X - match.StartB[0])) / length;
            var aligned = direction >= 0.985 && firstDistance <= 3 && lastDistance <= 3;
            if (!aligned)
            {
                continue;
            }

            var firstPosition = ((first.X - match.StartB[0]) * dx + (first.Y - match.StartB[1]) * dy) / length;
            var lastPosition = ((last.X - match.StartB[0]) * dx + (last.Y - match.StartB[1]) * dy) / length;
            var overlap = Math.Min(length, Math.Max(firstPosition, lastPosition)) - Math.Max(0, Math.Min(firstPosition, lastPosition));
            if (overlap < Math.Min(length, projectedLength) * 0.5)
            {
                continue;
            }

            result.Add(new MobileGuidanceLine(new MobileGuidancePoint(match.StartB[0] / targetWidth, match.StartB[1] / targetHeight),
                new MobileGuidancePoint(match.EndB[0] / targetWidth, match.EndB[1] / targetHeight)));
            if (result.Count == 40)
            {
                break;
            }
        }

        return result;
    }

    private static MobileGuidancePoint? Project(double[] point, double[] matrix, int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
    {
        var x = point[0] / sourceWidth;
        var y = point[1] / sourceHeight;
        var divisor = matrix[6] * x + matrix[7] * y + matrix[8];
        if (divisor < 0.1)
        {
            return null;
        }

        return new MobileGuidancePoint((matrix[0] * x + matrix[1] * y + matrix[2]) / divisor * targetWidth,
            (matrix[3] * x + matrix[4] * y + matrix[5]) / divisor * targetHeight);
    }
}
