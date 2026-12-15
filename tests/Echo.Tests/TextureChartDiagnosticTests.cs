using Echo.Resources;
using Echo.Models;
using Echo.Storage.Resources;
using Echo.Storage.Artifacts;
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
                chartReport: value => joined = value, boundaryPolicy: TextureChartBoundaryPolicy.Geometry);
            TextureChartReport? separated = null;
            var legacy = builder.Build(project, new ReconstructionScene(), mesh, default,
                chartReport: value => separated = value, boundaryPolicy: TextureChartBoundaryPolicy.Source);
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
            var project = new ProjectData { Settings = new Settings { TextureChartFaces = 16, TextureJointSolve = false } };
            TextureChartReport? report = null;
            var observed = builder.Build(project, new ReconstructionScene(), mesh, default,
                chartReport: value => report = value, boundaryPolicy: TextureChartBoundaryPolicy.Geometry);
            var repeated = builder.Build(project, new ReconstructionScene(), mesh, default, boundaryPolicy: TextureChartBoundaryPolicy.Geometry);
            Check(report!.FaceLimitedRegions > 0 && observed.All(patch => patch.Faces.Count <= TextureChartGrowth.Limit(16)),
                "The solver partition budget remains visible and adaptive growth stays bounded");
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
        tests.Run("Gentle surfaces grow beyond the solver budget while retaining allocation boundaries", () =>
        {
            var mesh = Grid(40);
            foreach (var point in mesh.Vertices)
            {
                point[2] = .003 * point[0] * point[0];
            }

            var sources = mesh.SourceImages.ToArray();
            var bands = Enumerable.Range(0, mesh.Faces.Count).Select(face => face / 2 % 40 < 20 ? 0 : 1).ToArray();
            TextureChartReport? report = null;
            var project = new ProjectData { Settings = new Settings { TextureChartFaces = 512, TextureSize = 8192 } };
            var patches = builder.Build(project, new ReconstructionScene(), mesh, default, priorityBands: bands,
                chartReport: value => report = value, boundaryPolicy: TextureChartBoundaryPolicy.Geometry);
            Check(patches.Any(patch => patch.Faces.Count > 512), "Low-curvature charts can exceed the sparse-solver budget");
            Check(patches.All(patch => patch.Faces.Count <= 4096), "Adaptive charts remain within the bounded growth allowance");
            Check(patches.All(patch => patch.Faces.Select(face => bands[face]).Distinct().Count() == 1),
                "Higher-resolution allocation bands remain separate");
            Check(patches.SelectMany(patch => patch.Faces).Order().SequenceEqual(Enumerable.Range(0, mesh.Faces.Count)),
                "Growth neither loses nor duplicates faces");
            Check(mesh.SourceImages.SequenceEqual(sources), "Growth does not change photograph provenance");
            var growth = report!.Attempts.Where(attempt => attempt.Phase == "grow").ToArray();
            Check(growth.Length > 0 && growth.All(attempt => attempt.Method is "planar" or "stitch"),
                "Oversized candidates never enter a sparse solver");
            Check(growth.Any(attempt => attempt.Failure == TextureChartFailure.None), "Growth passes the unchanged geometric gates");
        });
        tests.Run("Existing valid charts join across sharp folds without re-projecting", () =>
        {
            var mesh = Grid(20);
            var angle = 170 * Math.PI / 180;
            foreach (var point in mesh.Vertices.Where(point => point[0] > 10))
            {
                var distance = point[0] - 10;
                point[0] = 10 + distance * Math.Cos(angle);
                point[2] = distance * Math.Sin(angle);
            }

            var geometry = new TextureChartGeometry(mesh, default);
            var original = new List<TexturePatch>();
            foreach (var side in new[] { 0, 1 })
            {
                var faces = Enumerable.Range(0, mesh.Faces.Count).Where(face => (face / 2 % 20 < 10 ? 0 : 1) == side).ToList();
                var chart = new TextureChartMesh(geometry, faces);
                var coordinates = TexturePlanarMap.Solve(chart, default);
                Check(TextureChartValidation.Accept(chart, coordinates, default), "Each separate plane is a valid chart");
                original.Add(TextureChartPatch.Create(chart, faces, coordinates!));
            }

            var diagnostics = new TextureChartDiagnostics();
            var result = TextureChartGrowth.Grow(geometry, original, 512, null, default, diagnostics, false, null);
            Check(result.Count == 1 && result[0].Faces.Count == mesh.Faces.Count,
                "A developable sharp fold joins through its existing valid maps");
            var attempts = diagnostics.Finish(geometry, result, null, null, default).Attempts;
            Check(attempts.Count > 0 && attempts.All(attempt => attempt.Phase == "grow" && attempt.Method == "stitch"),
                "The sharp fold needs neither a projection nor an expensive solve");
            Check(attempts.Any(attempt => attempt.Failure == TextureChartFailure.None), "The joined map passes unchanged geometric validation");
        });
        tests.Run("Flat charts bypass iterative solves without weakening geometric validation", () =>
        {
            var mesh = Grid(20);
            TextureChartReport? report = null;
            var project = new ProjectData { Settings = new Settings { TextureChartFaces = 2048 } };
            var patches = builder.Build(project, new ReconstructionScene(), mesh, default,
                chartReport: value => report = value, boundaryPolicy: TextureChartBoundaryPolicy.Geometry);
            Check(patches.Count == 1, "The plane stays one continuous island");
            Check(report!.Attempts.All(attempt => attempt.Method == "planar"), "A plane requires no sparse matrix or iterative solve");
            Check(report.Attempts.All(attempt => attempt.Failure == TextureChartFailure.None), "Projection still passes every validation gate");
            var patch = patches.Single();
            var area = patch.Triangles.Sum(face =>
            {
                var a = patch.Coordinates[face[0]];
                var b = patch.Coordinates[face[1]];
                var c = patch.Coordinates[face[2]];
                return ((b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])) * .5;
            });
            Check(Math.Abs(area - 400) < 1e-6, "The full surface retains its world-space texture area");
        });
        tests.Run("Parallel chart workers preserve serial topology, coordinates and diagnostics", () =>
        {
            var mesh = Grid(20);
            foreach (var point in mesh.Vertices)
            {
                point[2] = Math.Sin(point[0] * .5) + Math.Cos(point[1] * .3);
            }

            var project = new ProjectData { Settings = new Settings { TextureChartFaces = 64, ComputeBackend = ComputeBackend.Cpu } };
            TextureChartReport? serialReport = null;
            TextureChartReport? parallelReport = null;
            var serial = new TexturePatchBuilder(new TextureChartOrienter()).Build(project, new ReconstructionScene(), mesh, default,
                chartReport: value => serialReport = value, boundaryPolicy: TextureChartBoundaryPolicy.Geometry);
            var parallel = new TexturePatchBuilder(new TextureChartOrienter(), workers: new FixedTextureChartWorkerPlanner(4))
                .Build(project, new ReconstructionScene(), mesh, default,
                    chartReport: value => parallelReport = value, boundaryPolicy: TextureChartBoundaryPolicy.Geometry);
            Check(serial.Count == parallel.Count, "Worker scheduling retains the number of charts");
            for (var chart = 0; chart < serial.Count; chart++)
            {
                Check(serial[chart].Faces.SequenceEqual(parallel[chart].Faces), "Worker scheduling retains face order");
                Check(serial[chart].Triangles.SelectMany(face => face).SequenceEqual(parallel[chart].Triangles.SelectMany(face => face)),
                    "Worker scheduling retains seam topology");
                foreach (var coordinate in serial[chart].Coordinates)
                {
                    Check(coordinate.Value.SequenceEqual(parallel[chart].Coordinates[coordinate.Key]), "Worker scheduling retains exact UV coordinates");
                }
            }

            Check(serialReport!.Attempts.SequenceEqual(parallelReport!.Attempts)
                && serialReport.RecursiveSplits == parallelReport.RecursiveSplits, "Parallel diagnostics aggregate every attempt exactly once");
        });
        tests.Run("Parallel chart workers preserve paged geometry under cache eviction", () =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "echo-paged-charts-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var session = new BulkDataSession(65536, 0);
                using var work = new WorkBuffers(session, directory);
                var mesh = Grid(20);
                var paged = work.Surface();
                foreach (var point in mesh.Vertices)
                {
                    point[2] = Math.Sin(point[0] * .5) + Math.Cos(point[1] * .3);
                    paged.Vertices.Add(point);
                }

                foreach (var face in mesh.Faces)
                {
                    paged.Faces.Add(face);
                }

                foreach (var source in mesh.SourceImages)
                {
                    paged.SourceImages.Add(source);
                }

                var project = new ProjectData { Settings = new Settings { TextureChartFaces = 64, ComputeBackend = ComputeBackend.Cpu } };
                var serial = new TexturePatchBuilder(new TextureChartOrienter()).Build(project, new ReconstructionScene(), mesh, default,
                    boundaryPolicy: TextureChartBoundaryPolicy.Geometry);
                var parallel = new TexturePatchBuilder(new TextureChartOrienter(), workers: new FixedTextureChartWorkerPlanner(4))
                    .Build(project, new ReconstructionScene(), paged, default, work: work,
                        boundaryPolicy: TextureChartBoundaryPolicy.Geometry);
                Check(serial.Count == parallel.Count, "Paging retains the same islands");
                for (var chart = 0; chart < serial.Count; chart++)
                {
                    Check(serial[chart].Faces.SequenceEqual(parallel[chart].Faces), "Paging retains face provenance");
                    Check(serial[chart].Triangles.SelectMany(face => face).SequenceEqual(parallel[chart].Triangles.SelectMany(face => face)),
                        "Paging retains duplicated seam corners");
                    Check(serial[chart].SourceVertices.SequenceEqual(parallel[chart].SourceVertices), "Paging retains geometric vertex mappings");
                    foreach (var coordinate in serial[chart].Coordinates)
                    {
                        Check(coordinate.Value.SequenceEqual(parallel[chart].Coordinates[coordinate.Key]), "Concurrent page reads retain exact UV coordinates");
                    }
                }

                Check(session.Statistics.Evictions > 0, "The fixture exercises eviction during chart construction");
                Check(session.Statistics.PeakResidentBytes <= 65536, "Parallel readers honour the shared page-cache budget");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        });
        tests.Run("Resident chart scratch preserves maps and releases its budget between layouts", () =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "echo-resident-charts-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var session = new BulkDataSession(16 * 1024 * 1024, 0);
                using var work = new WorkBuffers(session, directory);
                var mesh = Grid(20);
                foreach (var point in mesh.Vertices)
                {
                    point[2] = Math.Sin(point[0] * .5) + Math.Cos(point[1] * .3);
                }

                var project = new ProjectData { Settings = new Settings { TextureChartFaces = 64, ComputeBackend = ComputeBackend.Cpu } };
                var chartBuilder = new TexturePatchBuilder(new TextureChartOrienter(), workers: new FixedTextureChartWorkerPlanner(4));
                var reference = chartBuilder.Build(project, new ReconstructionScene(), mesh, default);
                var available = work.AvailableMemoryBytes;
                for (var candidate = 0; candidate < 2; candidate++)
                {
                    var resident = chartBuilder.Build(project, new ReconstructionScene(), mesh, default, work: work);
                    Check(work.AvailableMemoryBytes == available, "Each chart build releases its resident reservations");
                    Check(reference.Count == resident.Count, "Resident storage retains all charts");
                    for (var chart = 0; chart < reference.Count; chart++)
                    {
                        Check(reference[chart].Faces.SequenceEqual(resident[chart].Faces), "Resident storage retains face order");
                        Check(reference[chart].SourceVertices.SequenceEqual(resident[chart].SourceVertices), "Resident storage retains source mappings");
                        Check(reference[chart].Triangles.SelectMany(face => face).SequenceEqual(resident[chart].Triangles.SelectMany(face => face)),
                            "Resident storage retains seam topology");
                        foreach (var coordinate in reference[chart].Coordinates)
                        {
                            Check(coordinate.Value.SequenceEqual(resident[chart].Coordinates[coordinate.Key]),
                                "Returned UV maps remain exact after scratch disposal");
                        }
                    }
                }

                Check(session.Statistics.PeakResidentBytes <= 16 * 1024 * 1024, "Resident scratch honours the shared budget");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        });
        tests.Run("Chart worker admission respects region count and processing memory headroom", () =>
        {
            var planner = new TextureChartWorkerPlanner(new ProcessingResourcePlanner());
            var settings = new Settings { ProcessingMemoryBudgetMb = 256, TextureChartFaces = 8192 };
            Check(planner.Count(settings, 100) == 1, "Large sparse charts stay serial under a small memory budget");
            settings.ProcessingMemoryBudgetMb = 1024;
            Check(planner.Count(settings, 100) <= 2, "Large sparse workers fit within reserved headroom");
            settings.TextureChartFaces = 16;
            Check(planner.Count(settings, 100) == Math.Min(8, Environment.ProcessorCount), "Small charts use the bounded CPU allowance");
            Check(planner.Count(settings, 1) == 1, "A single region never admits unused workers");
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
