using Echo.Geometry;
using Echo.Models;
using Echo.Texturing.Adaptive;
using Echo.Texturing.Charts;
using Echo.Texturing.Layout;
using SkiaSharp;

namespace Echo.Tests;

public sealed class AdaptiveTextureTests
{
    private readonly ITextureLayoutPlanner planner;

    public AdaptiveTextureTests(ITextureLayoutPlanner planner)
    {
        this.planner = planner;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Adaptive UV allocation leaves manual and tiled layouts alone", () =>
        {
            var project = Project();
            Check(AdaptiveTexturePolicy.Enabled(project, null), "Default model should use automatic charts.");
            project.Settings.TextureJointSolve = true;
            Check(!AdaptiveTexturePolicy.Enabled(project, null), "Explicit joint solve lost.");
            project.Settings.TextureJointSolve = false;
            project.Settings.TextureChartAngle = 45;
            Check(!AdaptiveTexturePolicy.Enabled(project, null), "Custom angle lost.");
            project.Settings.TextureChartAngle = 60;
            project.Settings.OptimiseVegetation = true;
            Check(!AdaptiveTexturePolicy.Enabled(project, null), "Vegetation budget lost.");
            project.Settings.OptimiseVegetation = false;
            project.Settings.ProcessingKind = ProcessingKind.Lod;
            Check(!AdaptiveTexturePolicy.Enabled(project, null), "Tile layout changed.");
        });

        tests.Run("Normal covariance distinguishes a single bend from curvature in two directions", () =>
        {
            var flat = new NormalMoments(new V3(0, 0, 1));
            var right = new NormalMoments(new V3(1, 0, 0));
            var up = new NormalMoments(new V3(0, 1, 0));
            Check(flat.Deviation() == 0, "Planar deviation.");
            Check(((flat + right) / 2).Deviation() < .0001, "Single bend.");
            Check(Math.Abs(((flat + right + up) / 3).Deviation() - Math.Sqrt(1d / 3)) < 1e-7, "Two directions.");
        });

        tests.Run("Photographic support rejects hidden, back-facing and inferred triangles", () =>
        {
            var mesh = new Surface();
            foreach (var z in new[] { 4, 8, 4, 4 })
            {
                var start = mesh.Vertices.Count;
                mesh.Vertices.Add([-1, -1, z]);
                mesh.Vertices.Add([0, 2, z]);
                mesh.Vertices.Add([1, -1, z]);
                mesh.Faces.Add(start == 6 ? [start, start + 2, start + 1] : [start, start + 1, start + 2]);
            }

            var surface = new ChartSurface(new TextureChartGeometry(mesh, default), default);
            var camera = new ChartCamera(new CameraPose { FocalPixels = 256 }, new Photo { Width = 512, Height = 512 });
            var support = new double[4];
            camera.Accumulate(surface, [false, false, false, true], support, new float[64 * 64], new V3[4], default);
            Check(support.SequenceEqual([1d, 0d, 0d, 0d]), "Unexpected support.");
            Check(camera.Density(surface.Centres[0], surface.Normals[0]) == 64, "Wrong projected density.");
        });

        tests.Run("Chart allocation protects photographed faces surrounded by inferred surface", () =>
        {
            var mesh = Grid();
            var surface = new ChartSurface(new TextureChartGeometry(mesh, default), default);
            var inferred = Enumerable.Repeat(true, surface.Count).ToArray();
            var groups = Enumerable.Repeat(1, surface.Count).ToArray();
            inferred[1056] = false;
            groups[1056] = 0;
            var weights = Enumerable.Repeat(1d, surface.Count).ToArray();
            new ChartAllocation(surface, groups).Refine(inferred, weights, 8d / 4096, new TextureChartDiagnostics(), default);
            Check(groups[1056] == 0 && groups[0] == 1, "Protected photo allocation changed.");
        });

        tests.Run("Adaptive charts separate sustained detail without cutting out isolated scores", () =>
        {
            var mesh = Grid();
            var surface = new ChartSurface(new TextureChartGeometry(mesh, default), default);
            var inferred = mesh.SourceImages.Select(string.IsNullOrEmpty).ToArray();
            var groups = inferred.Select(value => value ? 1 : 0).ToArray();
            var weights = Enumerable.Range(0, surface.Count)
                .Select(face => !inferred[face] && face % 64 >= 32 ? 3d : 1d).ToArray();
            const int speck = 12 * 64 + 8;
            weights[speck] = 3;

            new ChartAllocation(surface, groups).Refine(inferred, weights, 8d / 1024, new TextureChartDiagnostics(), default);

            Check(groups[0] == 1, "Detail allocation changed a reduced region.");
            Check(groups[speck] == 0, "A single high score created an island.");
            Check(groups[20 * 64 + 48] == ChartAllocation.DetailedGroup, "Large detailed region lost its density band.");
            var parts = AdaptiveCharts.ConnectedParts(surface, new int[surface.Count], groups, default);
            Check(parts.Count == 3, "Expected one inferred and two photographic regions.");
        });

        tests.Run("Only protected charts receive a minimum relative density after unwrapping", () =>
        {
            var protectedPatch = new TexturePatch { Faces = { 0, 1 } };
            var ordinaryPatch = new TexturePatch { Faces = { 2, 3 } };
            var inferredPatch = new TexturePatch { Faces = { 4 } };
            int[] groups = [ChartAllocation.DetailedGroup, ChartAllocation.DetailedGroup, 0, 0, 1];
            ChartDetail.Assign([protectedPatch, ordinaryPatch, inferredPatch], [3, 1, 3, 1, 1], [1, 3, 1, 3, 1], groups);
            Check(protectedPatch.DetailScale == ChartAllocation.DetailFloor, "A cut diluted the high-detail region.");
            Check(ordinaryPatch.DetailScale == 1.5, "Ordinary chart lost area weighting.");
            Check(inferredPatch.DetailScale == 1, "Inferred chart gained detail.");
        });

        tests.Run("Photographed charts can grow into slack without taking a neighbour's gutter", () =>
        {
            var detail = Square(29, 2);
            detail.QuarterTurns = 1;
            var neighbour = Square(47, 3);
            neighbour.Inferred = true;
            var ordinary = Square(2, 1);
            var count = ChartExpansion.Expand([detail, neighbour, ordinary], 64, 2, 1, default);
            Check(count == 1 && detail.Bounds.Width > 12, "Free atlas space should enlarge the rotated chart");
            Check(neighbour.Bounds.Width == 12 && ordinary.Bounds.Width == 12, "Only enlarge detailed photographs");
            var atlas = new TextureAtlasOccupancy(64);
            foreach (var patch in new[] { detail, neighbour, ordinary })
            {
                var mask = TextureMaskBuilder.Build(patch, 1, 1, 2, patch.QuarterTurns, default);
                var x = (int)patch.AtlasBounds.Left - 2;
                var y = (int)patch.AtlasBounds.Top - 2;
                Check(atlas.CanPlace(mask, x, y), "Expanded chart overlapped its neighbour or left the atlas");
                atlas.Place(mask, x, y);
            }
        });

        tests.Run("A tight atlas retains its exact layout when no chart can expand", () =>
        {
            var first = Square(2, 3);
            var second = Square(19, 2);
            var original = second.AtlasBounds;
            Check(ChartExpansion.Expand([first, second], 34, 2, 1, default) == 0, "No extra room between touching masks");
            Check(second.AtlasBounds == original && second.Coordinates[2][1] == 12, "An unsuccessful attempt changed UVs");
            Check(first.Bounds.Width == 12 && first.DetailScale == 3, "An unsuccessful attempt changed scale");
        });

        tests.Run("Adaptive components retain partition order and breadth-first face order", () =>
        {
            var geometry = new TextureChartGeometry(Grid(), default);
            var surface = new ChartSurface(geometry, default);
            var labels = Enumerable.Range(0, surface.Count).Select(face => face / 512).ToArray();
            var groups = Enumerable.Range(0, surface.Count).Select(face => face % 64 / 10 % 2 * ChartAllocation.DetailedGroup).ToArray();
            var expected = Enumerable.Range(0, surface.Count).GroupBy(face => new { Region = labels[face], Group = groups[face] })
                .SelectMany(group => TextureChartRegions.ConnectedParts(geometry, group.ToList(), default)).ToList();
            var actual = AdaptiveCharts.ConnectedParts(surface, labels, groups, default);
            Check(actual.Count == expected.Count, "Component count changed.");
            for (var index = 0; index < expected.Count; index++)
            {
                Check(actual[index].SequenceEqual(expected[index]), "Component or face order changed.");
            }
        });

        tests.Run("Adaptive model packing is deterministic and covers every face once", () =>
        {
            var mesh = Grid();
            var project = Project();
            var scene = new ReconstructionScene
            {
                Cameras = [new CameraPose { ImageId = "frame", FocalPixels = 512 }]
            };
            var first = planner.Plan(project, scene, mesh, default);
            var second = planner.Plan(project, scene, mesh, default);
            var faces = first.Patches.SelectMany(patch => patch.Faces).Order();
            Check(faces.SequenceEqual(Enumerable.Range(0, mesh.Faces.Count)), "Missing or repeated triangle.");
            Check(first.Patches.All(patch => patch.DetailScale is >= 1 and <= 3), "Invalid detail scale.");
            Check(first.Patches.Any(patch => patch.DetailScale > 1), "No detail allocated.");
            Check(first.Patches.Any(patch => patch.Inferred == true), "Completion budget lost.");
            Check(first.TexelsPerWorldUnit == second.TexelsPerWorldUnit && first.TexelsPerWorldUnit > 0, "Packing scale varied.");
            Check(first.Patches.Count == second.Patches.Count, "Chart count varied.");
            for (var i = 0; i < first.Patches.Count; i++)
            {
                var a = first.Patches[i];
                var b = second.Patches[i];
                Check(a.Faces.SequenceEqual(b.Faces), "Chart membership varied.");
                Check(a.AtlasBounds == b.AtlasBounds && a.QuarterTurns == b.QuarterTurns, "Placement varied.");
                Check(a.Coordinates.Values.SelectMany(point => point).All(double.IsFinite), "Invalid UV.");
            }
        });
    }

    private TexturePatch Square(int left, double scale)
    {
        var patch = new TexturePatch
        {
            DetailScale = scale,
            Bounds = new SKRect(0, 0, 12, 12),
            AtlasBounds = new SKRect(left, 2, left + 12, 14),
            Triangles = { new[] { 0, 1, 2 }, new[] { 0, 2, 3 } }
        };
        patch.Coordinates.Add(0, [0, 0]);
        patch.Coordinates.Add(1, [12, 0]);
        patch.Coordinates.Add(2, [12, 12]);
        patch.Coordinates.Add(3, [0, 12]);
        return patch;
    }

    private ProjectData Project() => new()
    {
        Images = [new Photo { Id = "frame", Width = 1024, Height = 1024 }],
        Settings = new Settings { TextureSize = 4096, ComputeBackend = ComputeBackend.Cpu }
    };

    private Surface Grid()
    {
        var mesh = new Surface();
        for (var y = 0; y <= 32; y++)
        {
            for (var x = 0; x <= 32; x++)
            {
                mesh.Vertices.Add([x - 16, y - 16, 32 + x * .5]);
            }
        }

        for (var y = 0; y < 32; y++)
        {
            for (var x = 0; x < 32; x++)
            {
                var a = y * 33 + x;
                mesh.Faces.Add([a, a + 33, a + 34]);
                mesh.Faces.Add([a, a + 34, a + 1]);
                var source = y < 8 ? "" : "frame";
                mesh.SourceImages.Add(source);
                mesh.SourceImages.Add(source);
            }
        }

        return mesh;
    }
}
