using Echo.Models;

namespace Echo.Projects;

public sealed class SparseReviewPoints
{
    public SparseReviewPoints(IList<CloudPoint> points, HashSet<string> cameras)
    {
        var count = Math.Min(20000, points.Count);
        Positions = new List<double[]>(count);
        Photos = new List<string[]>(count);
        for (var index = 0; index < count; index++)
        {
            var point = points[(int)((long)index * points.Count / count)];
            Positions.Add(point.Position);
            Photos.Add(new[] { point.ImageA, point.ImageB }.Where(cameras.Contains).Distinct().ToArray());
        }
    }

    public List<double[]> Positions
    {
        get;
    }
    public List<string[]> Photos
    {
        get;
    }
}
