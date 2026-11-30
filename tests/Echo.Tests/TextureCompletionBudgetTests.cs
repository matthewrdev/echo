using Echo.Models;
using Echo.Texturing.Layout;

namespace Echo.Tests;

public sealed class TextureCompletionBudgetTests
{
    private readonly ITextureLayoutPlanner planner;
    private readonly ITexturePatchBuilder builder;

    public TextureCompletionBudgetTests(ITextureLayoutPlanner planner, ITexturePatchBuilder builder)
    {
        this.planner = planner;
        this.builder = builder;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Adjacent inferred faces stay separate from photographs through chart merging", () =>
        {
            var mesh = new Surface
            {
                Vertices = [[0, 0, 0], [1, 0, 0], [1, 1, 0], [0, 1, 0]],
                Faces = [[0, 1, 2], [0, 2, 3]],
                SourceImages = ["photo", ""]
            };
            var project = Project();
            var scene = new ReconstructionScene();
            var patches = builder.Build(project, scene, mesh, default);
            Check(patches.Count == 2, "Photographic and inferred neighbours cannot merge into one chart");
            var layout = planner.Plan(project, scene, mesh, default);
            var photographed = layout.Patches.Single(patch => patch.Faces.Contains(0));
            var inferred = layout.Patches.Single(patch => patch.Faces.Contains(1));
            Check(Math.Abs(Area(inferred) / Area(photographed) - 1d / 64) < 1e-8,
                "Equal-area inferred surfaces receive 64 times less UV area");
            Validate(layout, mesh);
        });
        tests.Run("A large closed hull cannot dominate the photographic atlas budget", () =>
        {
            var mesh = Mesh();
            var project = Project();
            var scene = new ReconstructionScene();
            var layout = planner.Plan(project, scene, mesh, default);
            var photographed = layout.Patches.Single(patch => patch.Faces.Contains(0));
            var inferred = layout.Patches.Single(patch => patch.Faces.Contains(2));
            Check(Area(inferred) / Area(photographed) <= .050001,
                "Even a hull 100 times larger is capped at five percent of photographic UV area");
            Validate(layout, mesh);

            mesh.SourceImages[2] = "photo";
            mesh.SourceImages[3] = "photo";
            var uniform = planner.Plan(project, scene, mesh, default);
            Check(layout.TexelsPerWorldUnit > uniform.TexelsPerWorldUnit * 4,
                "Recovered hull space materially increases actual packed photographic resolution");
            Console.WriteLine($"  Hull fixture: {uniform.TexelsPerWorldUnit:F2} -> {layout.TexelsPerWorldUnit:F2} photographic texels/unit");
        });
        tests.Run("Hull budgets survive painted priorities and vegetation candidates", () =>
        {
            var mesh = Mesh();
            var project = Project();
            project.Settings.VegetationTextureScale = .5;
            project.Settings.TexturePriority = new TexturePriorityPainting
            {
                AlignmentArtifact = "alignment",
                Strokes = [new TexturePriorityStroke
                {
                    Weight = 4,
                    Samples = [new TextureBrushSample { Centre = [7, 5, 0], Radius = 20, Depth = 1 }]
                }]
            };
            var layout = planner.Plan(project, new ReconstructionScene(), mesh, default,
                vegetationFaces: [false, false, true, true]);
            var photographedArea = layout.Patches.Where(patch => patch.Faces.Contains(0) || patch.Faces.Contains(1)).Sum(Area);
            var inferredArea = layout.Patches.Where(patch => patch.Faces.Contains(2) || patch.Faces.Contains(3)).Sum(Area);
            Check(inferredArea / photographedArea <= .050001, "Candidate layouts retain the hull reduction");
            Validate(layout, mesh);
        });
        tests.Run("Unassigned and wholly photographed meshes retain their existing UV budget", () =>
        {
            var project = Project();
            var scene = new ReconstructionScene();
            var mesh = Mesh();
            mesh.SourceImages = [];
            var unassigned = planner.Plan(project, scene, mesh, default);
            mesh.SourceImages = ["", "", "", ""];
            var inferred = planner.Plan(project, scene, mesh, default);
            mesh.SourceImages = ["photo", "photo", "photo", "photo"];
            var photographed = planner.Plan(project, scene, mesh, default);
            Check(unassigned.TexelsPerWorldUnit == inferred.TexelsPerWorldUnit
                && inferred.TexelsPerWorldUnit == photographed.TexelsPerWorldUnit,
                "Without a mixture of photographed and inferred faces the layout is unchanged");
        });
    }

    private ProjectData Project() => new()
    {
        Settings = new Settings { ComputeBackend = ComputeBackend.Cpu, TextureSize = 256 }
    };

    private Surface Mesh() => new()
    {
        Vertices = [[0, 0, 0], [1, 0, 0], [1, 1, 0], [0, 1, 0],
            [2, 0, 0], [12, 0, 0], [12, 10, 0], [2, 10, 0]],
        Faces = [[0, 1, 2], [0, 2, 3], [4, 5, 6], [4, 6, 7]],
        SourceImages = ["photo", "photo", "", ""]
    };

    private void Validate(TextureLayout layout, Surface mesh)
    {
        Check(layout.Patches.SelectMany(patch => patch.Faces).Order().SequenceEqual(Enumerable.Range(0, mesh.Faces.Count)),
            "Every hull and photographic face remains assigned exactly once");
        foreach (var patch in layout.Patches)
        {
            Check(patch.Faces.Select(face => string.IsNullOrEmpty(mesh.SourceImages[face])).Distinct().Count() == 1,
                "Charts never mix inferred and photographic faces");
            Check(patch.AtlasBounds.Left >= 4 && patch.AtlasBounds.Top >= 4, "Leading gutters remain reserved");
            Check(patch.AtlasBounds.Right <= 252 && patch.AtlasBounds.Bottom <= 252, "Trailing gutters remain reserved");
            Check(Area(patch) > 0, "Inferred UV triangles retain nonzero area");
        }
    }

    private double Area(TexturePatch patch) => patch.Triangles.Sum(triangle =>
    {
        var a = patch.Coordinates[triangle[0]];
        var b = patch.Coordinates[triangle[1]];
        var c = patch.Coordinates[triangle[2]];
        return Math.Abs((b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])) / 2;
    });

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception(message);
        }
    }
}
