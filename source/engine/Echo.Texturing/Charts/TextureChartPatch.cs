using Echo.Texturing.Layout;

namespace Echo.Texturing.Charts;

internal static class TextureChartPatch
{
    public static TexturePatch Create(TextureChartMesh chart,
        IReadOnlyList<int> faces, double[] coordinates)
    {
        var patch = new TexturePatch();
        patch.Faces.AddRange(faces);
        foreach (var triangle in chart.Triangles)
        {
            patch.Triangles.Add([triangle.A, triangle.B, triangle.C]);
        }
        for (var vertex = 0; vertex < chart.Points.Length; vertex++)
        {
            patch.SourceVertices.Add(vertex, chart.SourceVertices[vertex]);
            patch.Coordinates.Add(vertex, [coordinates[vertex * 2], coordinates[vertex * 2 + 1]]);
        }

        return patch;
    }
}
