using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Pipeline;
using Echo.Projects;
using System.Text.Json;
using SkiaSharp;

namespace Echo.Tests;

public sealed class TexturePriorityPipelineTests
{
    private readonly IProjectStoreFactory stores;
    private readonly IRunContextFactory contexts;
    private readonly IFileOperations files;
    private readonly IPipelineStage texture;

    public TexturePriorityPipelineTests(IProjectStoreFactory stores, IRunContextFactory contexts,
        IFileOperations files, IEnumerable<IPipelineStage> stages)
    {
        this.stores = stores;
        this.contexts = contexts;
        this.files = files;
        texture = stages.Single(stage => stage.Name == "texture");
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Texture material budgets use selected photo semantics without a geometry vegetation file", VerifyVegetationBudgets);
        tests.Run("Texture stage rebakes painted priorities, reuses unchanged painting and preserves earlier runs", () =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "echo-priority-pipeline-" + Guid.NewGuid().ToString("N"));
            var store = stores.Open(directory);
            store.Init("Texture priority test");
            try
            {
                store.Edit(project =>
                {
                    project.Settings.ComputeBackend = ComputeBackend.Cpu;
                    project.Settings.OptimiseVegetation = false;
                    project.Settings.TextureReuseIslands = true;
                    project.Settings.TextureSize = 256;
                });
                files.AtomicData(store.PathFor("artifacts/alignment/test/scene.json"), new ReconstructionScene());
                files.AtomicData(store.PathFor("artifacts/mesh/test/mesh.json"), new Surface
                {
                    Vertices = [[0, 0, 0], [1, 0, 0], [1, 1, 0], [0, 1, 0]],
                    Faces = [[0, 1, 2], [0, 2, 3]],
                    SourceImages = ["", ""]
                });
                var original = Bake(store);
                var layoutCount = Directory.GetDirectories(store.PathFor("artifacts/texture-layout")).Length;
                store.Edit(project => project.Settings.TextureReuseIslands = false);
                var reuseOff = Bake(store);
                store.Edit(project => project.Settings.TextureReuseColourTolerance = 8);
                var reuseTolerance = Bake(store);
                if (reuseOff.Artifacts["texture"] == original.Artifacts["texture"]
                    || reuseTolerance.Artifacts["texture"] == reuseOff.Artifacts["texture"])
                {
                    throw new Exception("Island reuse controls must invalidate the baked texture checkpoint.");
                }

                if (Directory.GetDirectories(store.PathFor("artifacts/texture-layout")).Length != layoutCount)
                {
                    throw new Exception("Island reuse changes must retain the initial geometric UV layout.");
                }

                store.Edit(project =>
                {
                    project.Settings.TextureReuseIslands = true;
                    project.Settings.TextureReuseColourTolerance = 3;
                });
                if (Bake(store).Artifacts["texture"] != original.Artifacts["texture"])
                {
                    throw new Exception("Restoring reuse defaults must reuse the original texture checkpoint.");
                }

                store.Edit(project => project.Settings.TextureCorrectLensFlare = true);
                var flare = Bake(store);
                var flareRepeated = Bake(store);
                if (flare.Artifacts["texture"] == original.Artifacts["texture"] || flare.Artifacts["texture"] != flareRepeated.Artifacts["texture"])
                {
                    throw new Exception("Flare opt-in must rebake once and then reuse its checkpoint.");
                }

                if (Directory.GetDirectories(store.PathFor("artifacts/texture-layout")).Length != layoutCount)
                {
                    throw new Exception("Photographic correction must reuse the UV layout.");
                }

                store.Edit(project => project.Settings.TextureCorrectLensFlare = false);
                if (Bake(store).Artifacts["texture"] != original.Artifacts["texture"])
                {
                    throw new Exception("Turning flare correction off must recover the original checkpoint.");
                }

                store.Edit(project => project.Settings.TexturePackingDivisor = 1);
                var finerPacking = Bake(store);
                if (finerPacking.Artifacts["texture"] == original.Artifacts["texture"]
                    || Directory.GetDirectories(store.PathFor("artifacts/texture-layout")).Length != layoutCount + 1)
                {
                    throw new Exception("Packing resolution must invalidate both the UV layout and baked texture.");
                }

                if (finerPacking.Artifacts["mesh"] != original.Artifacts["mesh"])
                {
                    throw new Exception("Packing resolution must preserve upstream geometry.");
                }

                store.Edit(project => project.Settings.TexturePackingDivisor = 0);
                if (Bake(store).Artifacts["texture"] != original.Artifacts["texture"])
                {
                    throw new Exception("Restoring default packing must recover the original texture checkpoint.");
                }

                store.Edit(project => project.Settings.TexturePriority = new TexturePriorityPainting
                {
                    AlignmentArtifact = "artifacts/alignment/test",
                    Strokes = [new TexturePriorityStroke { Weight = 4, Samples = [new TextureBrushSample { Radius = .8, Depth = .2 }] }]
                });
                var painted = Bake(store);
                var repeated = Bake(store);
                if (original.Artifacts["texture"] == painted.Artifacts["texture"] || painted.Artifacts["texture"] != repeated.Artifacts["texture"])
                {
                    throw new Exception("Painting must change the texture checkpoint, with deterministic reuse afterward.");
                }

                if (store.GetRun(original.Id).Snapshot.Settings.TexturePriority != null
                    || original.Artifacts["mesh"] != painted.Artifacts["mesh"])
                {
                    throw new Exception("Existing snapshots and upstream geometry must stay unchanged.");
                }

                if (!File.Exists(store.PathFor(painted.Artifacts["texture"] + "/atlas.jpg")))
                {
                    throw new Exception("Painted texture was not baked to disk.");
                }
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        });
    }

    private void VerifyVegetationBudgets()
    {
        var directory = Path.Combine(Path.GetTempPath(), "echo-vegetation-texture-" + Guid.NewGuid().ToString("N"));
        var store = stores.Open(directory);
        store.Init("Vegetation texture test");
        try
        {
            store.Edit(project =>
            {
                project.Settings.ComputeBackend = ComputeBackend.Cpu;
                project.Settings.TextureSuppressSky = false;
                project.Settings.OptimiseVegetation = true;
                project.Settings.TextureSize = 256;
                project.Images.Add(new Photo { Id = "photo", Source = "photo.jpg", Width = 64, Height = 64, FocalPixels = 64 });
            });
            using (var bitmap = new SKBitmap(64, 64))
            {
                bitmap.Erase(new SKColor(40, 90, 35));
                using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 95);
                files.AtomicBytes(store.PathFor("photo.jpg"), data.ToArray());
            }

            files.AtomicData(store.PathFor("artifacts/alignment/test/scene.json"), new ReconstructionScene
            {
                Cameras = [new CameraPose { ImageId = "photo" }]
            });
            files.AtomicData(store.PathFor("artifacts/mesh/test/mesh.json"), new Surface
            {
                Vertices = [[-1, -1, 10], [1, -1, 10], [0, 1, 10]],
                Faces = [[0, 1, 2]],
                SourceImages = ["photo"]
            });
            foreach (var material in new[] { "vegetation", "rock" })
            {
                var mapPath = "artifacts/semantic-image/" + material;
                files.AtomicData(store.PathFor(mapPath + "/semantics.json"), new SemanticMap
                {
                    ImageId = "photo",
                    Width = 16,
                    Height = 16,
                    Vegetation = Enumerable.Repeat(material == "vegetation" ? (byte)255 : (byte)0, 256).ToArray(),
                    Rock = Enumerable.Repeat(material == "rock" ? (byte)255 : (byte)0, 256).ToArray(),
                    Sky = new byte[256]
                });
                files.AtomicJson(store.PathFor($"artifacts/semantics/{material}/units.json"), new Dictionary<string, string> { ["photo"] = mapPath });
            }

            var plant = Bake(store, "artifacts/semantics/vegetation");
            using var plantTexture = JsonDocument.Parse(File.ReadAllText(store.PathFor(plant.Artifacts["texture"] + "/texture.json")));
            if (plantTexture.RootElement.GetProperty("vegetationChartCount").GetInt32() != 1)
            {
                throw new Exception("Photographed vegetation must receive a reduced texture budget with sky suppression disabled.");
            }

            var rock = Bake(store, "artifacts/semantics/rock");
            using var rockTexture = JsonDocument.Parse(File.ReadAllText(store.PathFor(rock.Artifacts["texture"] + "/texture.json")));
            if (rock.Artifacts["texture"] == plant.Artifacts["texture"]
                || rockTexture.RootElement.GetProperty("vegetationChartCount").GetInt32() != 0)
            {
                throw new Exception("Changed semantic evidence must invalidate both layout and texture and preserve rock detail.");
            }

            if (Bake(store, "artifacts/semantics/vegetation").Artifacts["texture"] != plant.Artifacts["texture"])
            {
                throw new Exception("Restoring semantic evidence must reuse the compatible texture.");
            }
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private RunData Bake(IProjectStore store, string? semanticsPath = null)
    {
        var run = new RunData
        {
            Id = Guid.NewGuid().ToString("N"),
            Target = "texture",
            Snapshot = store.Load(),
            Artifacts = new Dictionary<string, string> { ["alignment"] = "artifacts/alignment/test", ["mesh"] = "artifacts/mesh/test" }
        };
        if (semanticsPath != null)
        {
            run.Artifacts["semantics"] = semanticsPath;
        }

        using var context = contexts.Create(store, run, default, null);
        context.Start();
        texture.Execute(context);
        context.Complete();
        return run;
    }
}
