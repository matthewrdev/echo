using Echo.Texturing.Layout;

namespace Echo.Texturing.Charts;

/// <summary>Conservative X-axis buckets; final overlap decisions use the original predicates.</summary>
internal sealed class TextureChartOverlapIndex
{
    private readonly TexturePatch patch;
    private readonly int[] points;
    private readonly HashSet<int[]>[] buckets;
    private readonly double minimum;
    private readonly double span;

    public TextureChartOverlapIndex(TexturePatch patch)
    {
        this.patch = patch;
        points = patch.Coordinates.Keys.OrderBy(key => patch.Coordinates[key][0]).ToArray();
        minimum = points.Length == 0 ? 0 : patch.Coordinates[points[0]][0];
        span = points.Length == 0 ? 0 : patch.Coordinates[points[^1]][0] - minimum;
        buckets = Enumerable.Range(0, Math.Clamp(patch.Triangles.Count / 16, 1, 32)).Select(_ => new HashSet<int[]>()).ToArray();
        foreach (var triangle in patch.Triangles)
        {
            Add(triangle);
        }
    }

    public IEnumerable<KeyValuePair<int, double[]>> Points(double left, double right)
    {
        var low = 0;
        var high = points.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (patch.Coordinates[points[middle]][0] < left)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        for (var index = low; index < points.Length; index++)
        {
            var key = points[index];
            var point = patch.Coordinates[key];
            if (point[0] > right)
            {
                break;
            }

            yield return new KeyValuePair<int, double[]>(key, point);
        }
    }

    public IEnumerable<int[]> Triangles(double left, double right)
    {
        var seen = new HashSet<int[]>();
        for (var bucket = Bucket(left); bucket <= Bucket(right); bucket++)
        {
            foreach (var triangle in buckets[bucket])
            {
                if (seen.Add(triangle))
                {
                    yield return triangle;
                }
            }
        }
    }

    public void Add(int[] triangle) => Update(triangle, true);
    public void Remove(int[] triangle) => Update(triangle, false);

    private void Update(int[] triangle, bool add)
    {
        var a = patch.Coordinates[triangle[0]][0];
        var b = patch.Coordinates[triangle[1]][0];
        var c = patch.Coordinates[triangle[2]][0];
        var first = Bucket(Math.Min(a, Math.Min(b, c)));
        var last = Bucket(Math.Max(a, Math.Max(b, c)));
        for (var bucket = first; bucket <= last; bucket++)
        {
            if (add)
            {
                buckets[bucket].Add(triangle);
            }
            else
            {
                buckets[bucket].Remove(triangle);
            }
        }
    }

    private int Bucket(double x) => span > 0 && double.IsFinite(span)
        ? Math.Clamp((int)((x - minimum) / span * buckets.Length), 0, buckets.Length - 1) : 0;
}
