namespace Echo.Texturing.Charts;

internal static class TextureChartDistortion
{
    public static double[] Measure(TextureChartMesh chart, double[]? coordinates, CancellationToken cancellation)
    {
        var scores = new double[chart.Triangles.Count];
        if (coordinates == null)
        {
            return scores;
        }

        for (var face = 0; face < scores.Length; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            var triangle = chart.Triangles[face];
            var a = triangle[0];
            var b = triangle[1];
            var c = triangle[2];
            var edge = chart.Points[b] - chart.Points[a];
            var other = chart.Points[c] - chart.Points[a];
            var length = edge.Length;
            var x = edge.Dot(other) / length;
            var y = edge.Cross(other).Length / length;
            var j00 = (coordinates[b * 2] - coordinates[a * 2]) / length;
            var j10 = (coordinates[b * 2 + 1] - coordinates[a * 2 + 1]) / length;
            var j01 = (coordinates[c * 2] - coordinates[a * 2] - j00 * x) / y;
            var j11 = (coordinates[c * 2 + 1] - coordinates[a * 2 + 1] - j10 * x) / y;
            var determinant = j00 * j11 - j01 * j10;
            var trace = j00 * j00 + j01 * j01 + j10 * j10 + j11 * j11;
            var maximum = Math.Sqrt((trace + Math.Sqrt(Math.Max(0, trace * trace - 4 * determinant * determinant))) * .5);
            var minimum = determinant / maximum;
            scores[face] = !(minimum > 0) || !double.IsFinite(maximum)
                ? 1e6 : Math.Max(maximum / 2, Math.Max(.5 / minimum, maximum / minimum / 3));
        }

        return scores;
    }
}
