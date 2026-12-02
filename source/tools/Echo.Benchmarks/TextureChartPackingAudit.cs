using Echo.Geometry;
using Echo.Models;
using Echo.Texturing.Layout;

namespace Echo.Benchmarks;

internal static class TextureChartPackingAudit
{
    public static TextureChartAuditResult Measure(Surface mesh, IReadOnlyList<TexturePatch> patches,
        double scale, int size, CancellationToken cancellation)
    {
        var owners = Enumerable.Repeat(-1, checked(size * size)).ToArray();
        var seen = new bool[mesh.Faces.Count];
        var repeats = 0;
        var folded = 0;
        var overlaps = 0L;
        var uvArea = 0d;
        var photoUvArea = 0d;
        var photoArea = 0d;
        var stretched = 0d;
        var lowDensity = 0d;
        foreach (var patch in patches)
        {
            for (var index = 0; index < patch.Faces.Count; index++)
            {
                cancellation.ThrowIfCancellationRequested();
                var face = patch.Faces[index];
                if (seen[face])
                {
                    repeats++;
                }

                seen[face] = true;
                var triangle = patch.Triangles[index];
                var a = patch.Coordinates[triangle[0]];
                var b = patch.Coordinates[triangle[1]];
                var c = patch.Coordinates[triangle[2]];
                var determinant = Cross(b[0] - a[0], b[1] - a[1], c[0] - a[0], c[1] - a[1]);
                if (!(determinant > 0))
                {
                    folded++;
                }

                uvArea += Math.Abs(determinant) * .5;
                if (!string.IsNullOrEmpty(mesh.SourceImages[face]))
                {
                    var edge = new V3(mesh.Vertices[patch.SourceVertex(triangle[1])]) - new V3(mesh.Vertices[patch.SourceVertex(triangle[0])]);
                    var other = new V3(mesh.Vertices[patch.SourceVertex(triangle[2])]) - new V3(mesh.Vertices[patch.SourceVertex(triangle[0])]);
                    var area = edge.Cross(other).Length;
                    var length = edge.Length;
                    var x = edge.Dot(other) / length;
                    var y = area / length;
                    var j00 = (b[0] - a[0]) / length;
                    var j10 = (b[1] - a[1]) / length;
                    var j01 = (c[0] - a[0] - j00 * x) / y;
                    var j11 = (c[1] - a[1] - j10 * x) / y;
                    var jacobian = j00 * j11 - j01 * j10;
                    var trace = j00 * j00 + j01 * j01 + j10 * j10 + j11 * j11;
                    var maximum = Math.Sqrt((trace + Math.Sqrt(Math.Max(0, trace * trace - 4 * jacobian * jacobian))) * .5);
                    var minimum = jacobian / maximum;
                    photoArea += area * .5;
                    photoUvArea += Math.Abs(determinant) * .5;
                    stretched += maximum > minimum * 3 ? area * .5 : 0;
                    lowDensity += minimum < .5 ? area * .5 : 0;
                }

                overlaps += Rasterize(patch, triangle, face, owners, size, scale);
            }
        }

        return new TextureChartAuditResult
        {
            Coverage = uvArea * scale * scale / ((double)size * size),
            PhotographicTexelsPerWorldUnit = Math.Sqrt(photoUvArea / Math.Max(photoArea, 1e-30)) * scale,
            PhotographicAreaAboveThreeToOneStretch = stretched / Math.Max(photoArea, 1e-30),
            PhotographicAreaBelowHalfDensity = lowDensity / Math.Max(photoArea, 1e-30),
            FoldedTriangles = folded,
            OverlappingPixelSamples = overlaps,
            MissingFaces = seen.Count(value => !value),
            RepeatedFaces = repeats
        };
    }

    private static long Rasterize(TexturePatch patch, int[] triangle, int face, int[] owners, int size, double scale)
    {
        var a = patch.Coordinate(triangle[0], patch.QuarterTurns);
        var b = patch.Coordinate(triangle[1], patch.QuarterTurns);
        var c = patch.Coordinate(triangle[2], patch.QuarterTurns);
        var ax = patch.AtlasBounds.Left + a.X * scale;
        var ay = patch.AtlasBounds.Top + a.Y * scale;
        var bx = patch.AtlasBounds.Left + b.X * scale;
        var by = patch.AtlasBounds.Top + b.Y * scale;
        var cx = patch.AtlasBounds.Left + c.X * scale;
        var cy = patch.AtlasBounds.Top + c.Y * scale;
        var left = Math.Max(0, (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx))));
        var right = Math.Min(size - 1, (int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx))));
        var top = Math.Max(0, (int)Math.Floor(Math.Min(ay, Math.Min(by, cy))));
        var bottom = Math.Min(size - 1, (int)Math.Ceiling(Math.Max(ay, Math.Max(by, cy))));
        var overlaps = 0L;
        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                var px = x + .5;
                var py = y + .5;
                var inside = Cross(bx - ax, by - ay, px - ax, py - ay) > 1e-8
                    && Cross(cx - bx, cy - by, px - bx, py - by) > 1e-8
                    && Cross(ax - cx, ay - cy, px - cx, py - cy) > 1e-8;
                if (!inside)
                {
                    continue;
                }

                var offset = y * size + x;
                if (owners[offset] >= 0 && owners[offset] != face)
                {
                    overlaps++;
                }

                owners[offset] = face;
            }
        }

        return overlaps;
    }

    private static double Cross(double ax, double ay, double bx, double by) => ax * by - ay * bx;
}
