using Echo.Models;
using Echo.Texturing.Charts;
using Echo.Texturing.Layout;

namespace Echo.Tests;

public sealed class TextureChartDiagnosticTests
{
    private readonly ITexturePatchBuilder builder;

    public TextureChartDiagnosticTests(ITexturePatchBuilder builder)
    {
        this.builder = builder;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Geometry-only comparison measures source boundaries while the default protects photo density", () =>
        {
            var mesh = Grid(10);
            var sources = mesh.SourceImages.ToArray();
            var project = new ProjectData { Settings = new Settings { TextureChartFaces = 2048 } };
            TextureChartReport? joined = null;
            var geometry = builder.Build(project, new ReconstructionScene(), mesh, default,
                chartReport: value => joined = value, preserveSourceBoundaries: false);
            TextureChartReport? separated = null;
            var legacy = builder.Build(project, new ReconstructionScene(), mesh, default,
                chartReport: value => separated = value);
            Check(geometry.Count == 1 && legacy.Count == mesh.Faces.Count, "A continuous plane is not cut into a chart per source-colour region");
            Check(joined!.SourceBoundaryEdges > 0 && joined.HardBoundaryEdges == 0, "Source boundaries are counted separately from mandatory seams");
            Check(separated!.HardBoundaryEdges == joined.SourceBoundaryEdges, "Explicit allocation boundaries remain mandatory");
            Check(joined.FinalCharts == geometry.Count && joined.Faces == mesh.Faces.Count, "Report matches the actual output");
            Check(mesh.SourceImages.SequenceEqual(sources), "Chart construction preserves source provenance");
            Check(geometry.SelectMany(patch => patch.Faces).Order().SequenceEqual(Enumerable.Range(0, mesh.Faces.Count)), "Every face is retained exactly once");
        });
        tests.Run("Diagnostic observation does not change UV results and records the triangle limit", () =>
        {
            var mesh = Grid(10);
            var project = new ProjectData { Settings = new Settings { TextureChartFaces = 16 } };
            TextureChartReport? report = null;
            var observed = builder.Build(project, new ReconstructionScene(), mesh, default,
                chartReport: value => report = value, preserveSourceBoundaries: false);
            var repeated = builder.Build(project, new ReconstructionScene(), mesh, default, preserveSourceBoundaries: false);
            Check(report!.FaceLimitedRegions > 0 && observed.All(patch => patch.Faces.Count <= 16), "The face cap remains enforced and visible");
            Check(observed.Count == repeated.Count, "Diagnostics do not change the number of charts");
            for (var chart = 0; chart < observed.Count; chart++)
            {
                Check(observed[chart].Faces.SequenceEqual(repeated[chart].Faces), "Chart membership is deterministic");
                foreach (var coordinate in observed[chart].Coordinates)
                {
                    Check(coordinate.Value.SequenceEqual(repeated[chart].Coordinates[coordinate.Key]), "UVs are identical with and without observation");
                }
            }
        });
        tests.Run("UV failures distinguish solver failure, topology, foldovers and stretch", () =>
        {
            var mesh = Grid(1);
            var geometry = new TextureChartGeometry(mesh, default);
            var chart = new TextureChartMesh(geometry, [0, 1]);
            var diagnostics = new TextureChartDiagnostics();
            Check(!TextureChartValidation.Accept(chart, null, default, diagnostics: diagnostics), "A missing solution is rejected");
            Check(!TextureChartValidation.Accept(chart, [0, 0, 1, 0, 1, 1, 1, 0], default, diagnostics: diagnostics), "A collapsed or flipped triangle is rejected");
            Check(!TextureChartValidation.Accept(chart, [0, 0, 100, 0, 100, .01, 0, .01], default, diagnostics: diagnostics), "Severe stretch is rejected");
            Check(!TextureChartValidation.Accept(chart, [double.NaN, 0, 1, 0, 1, 1, 0, 1], default, diagnostics: diagnostics), "Non-finite UVs are rejected");
            var closed = new Surface
            {
                Vertices = [[0, 0, 0], [1, 0, 0], [0, 1, 0], [0, 0, 1]],
                Faces = [[0, 2, 1], [0, 1, 3], [1, 2, 3], [2, 0, 3]]
            };
            var closedChart = new TextureChartMesh(new TextureChartGeometry(closed, default), [0, 1, 2, 3]);
            Check(!TextureChartValidation.Accept(closedChart, null, default, diagnostics: diagnostics), "A closed chart requires a topological cut");
            var report = diagnostics.Finish(geometry, [], null, null, default);
            var reasons = report.Attempts.Select(attempt => attempt.Failure).ToHashSet();
            foreach (var reason in new[] { TextureChartFailure.Solver, TextureChartFailure.Topology, TextureChartFailure.Foldover, TextureChartFailure.SevereDistortion, TextureChartFailure.NonFinite })
            {
                Check(reasons.Contains(reason), $"Expected a distinct {reason} diagnostic");
            }

            Check(report.Attempts.Sum(attempt => attempt.TriangleVisits) == 12, "Triangle visits count attempted work, not unique affected geometry");
        });
        tests.Run("Mixed chart inferred area does not inflate the separate hull budget", () =>
        {
            var mixed = new TexturePatch();
            mixed.Faces.AddRange([0, 1]);
            mixed.Triangles.AddRange([[0, 1, 2], [0, 2, 3]]);
            mixed.Coordinates.Add(0, [0, 0]);
            mixed.Coordinates.Add(1, [1, 0]);
            mixed.Coordinates.Add(2, [1, 1]);
            mixed.Coordinates.Add(3, [0, 1]);
            var hull = new TexturePatch();
            hull.Faces.Add(2);
            hull.Triangles.Add([0, 1, 2]);
            hull.Coordinates.Add(0, [0, 0]);
            hull.Coordinates.Add(1, [100, 0]);
            hull.Coordinates.Add(2, [0, 100]);
            TextureCompletionBudget.Apply([mixed, hull], [false, true, true], default);
            var a = hull.Coordinates[1];
            var b = hull.Coordinates[2];
            Check(Math.Abs(a[0] * b[1] * .5 - .025) < 1e-10, "The hull receives five percent of photographic area only");
            Check(mixed.Coordinates[2].SequenceEqual(new[] { 1d, 1d }), "Mixed-chart photography is not downscaled");
        });
    }

    private Surface Grid(int size)
    {
        var mesh = new Surface();
        for (var y = 0; y <= size; y++)
        {
            for (var x = 0; x <= size; x++)
            {
                mesh.Vertices.Add([x, y, 0]);
            }
        }

        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var a = y * (size + 1) + x;
                mesh.Faces.Add([a, a + 1, a + size + 2]);
                mesh.Faces.Add([a, a + size + 2, a + size + 1]);
                mesh.SourceImages.Add("photo");
                mesh.SourceImages.Add("");
            }
        }

        return mesh;
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
