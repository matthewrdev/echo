using Echo.Imaging;
using Echo.Models;

namespace Echo.Projects;

public static class PhotoOverlapSimilarity
{
    public static bool Matches(GrayscaleImage left, GrayscaleImage right, PhotoTrimmingOptions options)
    {
        if (left.Width != right.Width || left.Height != right.Height)
        {
            return false;
        }

        var overlap = options.MinimumOverlapPercent / 100;
        var minimumCorrelation = Math.Min(options.MinimumSimilarityPercent, 60 + .4 * options.MinimumCaptureLikenessPercent) / 100;
        var horizontal = (int)(left.Width * (1 - overlap));
        var vertical = (int)(left.Height * (1 - overlap));
        if (MatchesShift(left, right, 0, 0, minimumCorrelation))
        {
            return true;
        }

        for (var y = -vertical; y <= vertical; y++)
        {
            for (var x = -horizontal; x <= horizontal; x++)
            {
                var enoughOverlap = (left.Width - Math.Abs(x)) * (left.Height - Math.Abs(y)) >= left.Width * left.Height * overlap;
                if (!enoughOverlap || Correlation(left, right, x, y, 0, 0, 1, 1, 8) < minimumCorrelation - .1)
                {
                    continue;
                }

                if (MatchesShift(left, right, x, y, minimumCorrelation))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool MatchesShift(GrayscaleImage left, GrayscaleImage right, int x, int y, double minimumCorrelation)
    {
        if (Correlation(left, right, x, y, 0, 0, 1, 1, 2) < minimumCorrelation)
        {
            return false;
        }

        for (var regionY = 0; regionY < 2; regionY++)
        {
            for (var regionX = 0; regionX < 2; regionX++)
            {
                if (Correlation(left, right, x, y, regionX, regionY, 2, 2, 2) < minimumCorrelation - .05)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static double Correlation(GrayscaleImage left, GrayscaleImage right, int dx, int dy, int column, int row, int columns, int rows, int step)
    {
        var x0 = Math.Max(0, -dx);
        var y0 = Math.Max(0, -dy);
        var width = left.Width - Math.Abs(dx);
        var height = left.Height - Math.Abs(dy);
        double sumA = 0, sumB = 0, squareA = 0, squareB = 0, product = 0;
        var count = 0;
        for (var y = y0 + height * row / rows; y < y0 + height * (row + 1) / rows; y += step)
        {
            for (var x = x0 + width * column / columns; x < x0 + width * (column + 1) / columns; x += step)
            {
                var a = left.Pixels[y * left.Width + x];
                var b = right.Pixels[(y + dy) * right.Width + x + dx];
                sumA += a;
                sumB += b;
                squareA += a * a;
                squareB += b * b;
                product += a * b;
                count++;
            }
        }

        if (count < 16)
        {
            return -1;
        }

        var varianceA = squareA / count - Math.Pow(sumA / count, 2);
        var varianceB = squareB / count - Math.Pow(sumB / count, 2);
        var covariance = product / count - sumA * sumB / count / count;
        var changedExposure = Math.Abs(sumA - sumB) / count > .08;
        var weakTexture = Math.Min(varianceA, varianceB) < .0001;
        if (changedExposure || weakTexture)
        {
            return -1;
        }

        return covariance / Math.Sqrt(varianceA * varianceB);
    }
}
