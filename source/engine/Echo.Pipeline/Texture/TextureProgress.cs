using Echo.Models;

namespace Echo.Pipeline.Texture;

internal sealed class TextureProgress
{
    private readonly Action<OperationProgress> report;
    private readonly string[] steps;
    private int index;

    public TextureProgress(Settings settings, Action<OperationProgress> report, bool tiled = false)
    {
        this.report = report;
        var plan = new List<string> { "Load inputs", "UV charts", "Atlas packing" };
        if (settings.OptimiseVegetation && settings.VegetationTextureScale < 1)
        {
            plan.Add("Vegetation budget");
        }

        plan.Add("UV mesh");
        if (!tiled)
        {
            plan.AddRange(["Seam indexing", "Seam sampling", "Exposure correction", "Local seam correction"]);
        }

        plan.AddRange(["Texture projection", "Inferred texture completion"]);
        if (settings.TextureSeamBlendPixels > 0)
        {
            plan.Add("Seam softening");
        }

        if (settings.TextureCorrectLensFlare)
        {
            plan.Add("Lens flare correction");
        }

        if (settings.TextureCorrectLensFlare || settings.TextureRestoration is { Strokes.Count: > 0 })
        {
            plan.Add("Photo restoration");
        }

        plan.AddRange(["Atlas gutters", "Atlas background", "Atlas pixels"]);
        if (settings.TextureReuseIslands)
        {
            plan.Add("Island reuse");
        }
        if (settings.TextureColourEnhancement > 0)
        {
            plan.Add("Colour enhancement");
        }

        if (settings.ColourGrade is { IsIdentity: false })
        {
            plan.Add("Colour grading");
        }

        plan.Add("Atlas encoding");
        if (!tiled)
        {
            plan.Add("Atlas variants");
        }

        plan.Add("Save texture");
        steps = plan.ToArray();
    }

    public void Report(OperationProgress progress)
    {
        var next = Array.IndexOf(steps, progress.Operation);
        if (next >= 0)
        {
            index = next;
        }

        report(progress with
        {
            StageSteps = steps,
            StageStepIndex = index
        });
    }
}
