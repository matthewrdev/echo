using Echo.Models;

namespace Echo.Mobile;

public static class MobileGuidanceCorrespondenceSelector
{
    public static List<MobileGuidanceCorrespondence> Select(IReadOnlyList<Match> verified, int sourceWidth, int sourceHeight,
        int targetWidth, int targetHeight)
    {
        // Bound density in each image region so a textured corner cannot fill the whole overlay.
        return verified.GroupBy(match => Math.Clamp((int)(match.B[0] * 3 / targetWidth), 0, 2)
                + 3 * Math.Clamp((int)(match.B[1] * 3 / targetHeight), 0, 2))
            .SelectMany(cell => cell.OrderBy(match => match.Score).Take(4))
            .Select(match => new MobileGuidanceCorrespondence(
                new MobileGuidancePoint(match.A[0] / sourceWidth, match.A[1] / sourceHeight),
                new MobileGuidancePoint(match.B[0] / targetWidth, match.B[1] / targetHeight)))
            .ToList();
    }
}
