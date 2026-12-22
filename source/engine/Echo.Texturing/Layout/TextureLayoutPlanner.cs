using Echo.Models;
using Echo.Storage;
using Echo.Storage.Resources;
using Echo.Telemetry;
using Echo.Texturing.Adaptive;

namespace Echo.Texturing.Layout;

public sealed class TextureLayoutPlanner : ITextureLayoutPlanner
{
    private readonly ITexturePatchBuilder builder;
    private readonly ITexturePatchPacker packer;
    private readonly IPerformanceTrace? trace;

    public TextureLayoutPlanner(ITexturePatchBuilder builder, ITexturePatchPacker packer,
        IPerformanceTrace? trace = null)
    {
        this.builder = builder;
        this.packer = packer;
        this.trace = trace;
    }

    /// <summary>Builds and packs texture charts, choosing atlas resolution and per-chart sampling density.</summary>
    public TextureLayout Plan(ProjectData project, ReconstructionScene scene, Surface mesh,
        CancellationToken cancellation, Action<string>? progress = null, IReadOnlyList<bool>? vegetationFaces = null,
        WorkBuffers? work = null, Action<OperationProgress>? operationProgress = null)
    {
        if (vegetationFaces != null && vegetationFaces.Count != mesh.Faces.Count)
        {
            throw new ArgumentException("Expected one classification per surface face.", nameof(vegetationFaces));
        }

        progress?.Invoke("Unwrapping and packing connected surface charts…");
        operationProgress?.Invoke(new OperationProgress("UV charts", "Preparing surface charts and texture priorities…") { Steps = [] });
        var resolution = new TextureResolutionPlan(project.Settings.TextureSize, project.Settings.TextureGutter, project.Settings.TexturePackingDivisor);
        progress?.Invoke($"Packing on a {resolution.MinimumSize:N0} × {resolution.MinimumSize:N0} grid for the {project.Settings.TextureSize:N0} atlas (1:{resolution.Scale:0.##}).");
        var priorities = TexturePriorityBudget.Classify(mesh, project.Settings.TexturePriority, cancellation);
        if (priorities != null)
        {
            progress?.Invoke($"Applying painted texture priorities to {priorities.Count(band => band != 0):N0} surface faces…");
        }

        var patches = builder.Build(project, scene, mesh, cancellation, progress: progress, work: work, priorityBands: priorities, operationProgress: operationProgress);
        if (vegetationFaces != null)
        {
            foreach (var patch in patches)
            {
                patch.Vegetation ??= TextureVegetationBudget.IsVegetation(patch, vegetationFaces);
            }
        }

        TexturePriorityBudget.Apply(patches, priorities);
        var inferred = TextureCompletionBudget.Classify(mesh);
        var completionCharts = TextureCompletionBudget.Apply(patches, inferred, cancellation);
        if (completionCharts > 0)
        {
            progress?.Invoke($"Reducing texture allocation for {completionCharts:N0} inferred surface charts to preserve photographic detail…");
        }

        foreach (var patch in patches)
        {
            if (patch.DetailScale is double scale)
            {
                TextureCompletionBudget.Scale(patch, scale);
            }
        }

        double baseline;
        using (var packing = trace?.Begin("Pack baseline texture charts", PerformanceSpanKind.Operation, PerformanceBackend.Mixed))
        {
            baseline = packer.Pack(patches, resolution.MinimumSize, resolution.MinimumGutter, cancellation, progress, project.Settings.ComputeBackend, operationProgress);
            packing?.Measure(patches.Count);
        }

        if (patches.Count > 0 && patches[0].DetailScale.HasValue)
        {
            using var expansion = trace?.Begin("Expand photographic charts", PerformanceSpanKind.Operation, PerformanceBackend.Cpu);
            var expanded = ChartExpansion.Expand(patches, resolution.MinimumSize, resolution.MinimumGutter, baseline, cancellation);
            expansion?.Measure(expanded);
        }

        var best = new TextureLayout { Patches = patches, TexelsPerWorldUnit = baseline, BaselineTexelsPerWorldUnit = baseline };
        var optimise = vegetationFaces != null && vegetationFaces.Any(value => value) && project.Settings.VegetationTextureScale < 1;
        if (!optimise)
        {
            return ScaleToAtlasResolution(best, resolution);
        }

        best = CompareVegetationLayouts(project, scene, mesh, vegetationFaces!, priorities, inferred,
            best, resolution, cancellation, progress, work, operationProgress);
        return ScaleToAtlasResolution(best, resolution);
    }

    private TextureLayout CompareVegetationLayouts(ProjectData project, ReconstructionScene scene, Surface mesh,
        IReadOnlyList<bool> vegetationFaces, IReadOnlyList<int>? priorities, IReadOnlyList<bool>? inferred,
        TextureLayout baselineLayout, TextureResolutionPlan resolution, CancellationToken cancellation,
        Action<string>? progress, WorkBuffers? work, Action<OperationProgress>? operationProgress)
    {
        var patches = baselineLayout.Patches;
        var baseline = baselineLayout.TexelsPerWorldUnit;
        var best = baselineLayout;
        var bestReducedFaces = 0;

        // Cutting many tiny vegetation islands can spend more on gutters than
        // it saves in texels. Measure both layouts against the unchanged layout;
        // never trade away rock density merely to reduce vegetation charts.
        for (var split = 0; split < 2; split++)
        {
            operationProgress?.Invoke(new OperationProgress("Vegetation budget", $"Comparing vegetation layout {split + 1}/2…") { Steps = [] });
            Action<OperationProgress> candidateProgress = update => operationProgress?.Invoke(update with { Operation = "Vegetation budget" });
            progress?.Invoke(split == 0 ? "Comparing vegetation texture budgets on existing charts…"
                : "Comparing separate vegetation charts, including their padding cost…");
            var candidate = split == 0 ? CopyPatchGeometry(patches)
                : builder.Build(project, scene, mesh, cancellation, vegetationFaces, progress, work, priorities, candidateProgress);
            if (split != 0)
            {
                TexturePriorityBudget.Apply(candidate, priorities);
                TextureCompletionBudget.Apply(candidate, inferred, cancellation);
            }

            var vegetationScale = TextureVegetationBudget.ResolveScale(candidate, vegetationFaces, project.Settings.VegetationTextureScale);
            var count = TextureVegetationBudget.Apply(candidate, vegetationFaces, vegetationScale);
            if (count == 0)
            {
                continue;
            }

            double? scale;
            using (var packing = trace?.Begin("Pack vegetation texture candidate", PerformanceSpanKind.Operation, PerformanceBackend.Mixed))
            {
                scale = packer.TryPack(candidate, resolution.MinimumSize, resolution.MinimumGutter, cancellation, progress, project.Settings.ComputeBackend, candidateProgress);
                packing?.Measure(candidate.Count);
            }

            var reducedFaces = candidate.Where(patch => TextureVegetationBudget.IsVegetation(patch, vegetationFaces))
                .Sum(patch => patch.Faces.Count);
            var improvesCoverage = reducedFaces > bestReducedFaces;
            var improvesDensity = reducedFaces == bestReducedFaces && scale >= best.TexelsPerWorldUnit;
            var preservesRock = scale.HasValue && scale.Value >= baseline;
            if (preservesRock && (improvesCoverage || improvesDensity))
            {
                bestReducedFaces = reducedFaces;
                best = new TextureLayout
                {
                    Patches = candidate,
                    TexelsPerWorldUnit = scale!.Value,
                    BaselineTexelsPerWorldUnit = baseline,
                    VegetationChartCount = count
                };
            }
        }

        if (best.VegetationChartCount == 0)
        {
            progress?.Invoke("Vegetation texture reduction could not be applied without reducing rock detail; mixed charts or padding prevented the requested budget.");
        }

        progress?.Invoke($"Vegetation budget: {best.VegetationChartCount:N0} reduced charts; rock texel density {100 * (best.TexelsPerWorldUnit / baseline - 1):F2}% above the unchanged layout.");
        return best;
    }

    private TextureLayout ScaleToAtlasResolution(TextureLayout layout, TextureResolutionPlan resolution)
    {
        foreach (var patch in layout.Patches)
        {
            var bounds = patch.AtlasBounds;
            patch.AtlasBounds = new SkiaSharp.SKRect((float)(bounds.Left * resolution.Scale),
                (float)(bounds.Top * resolution.Scale), (float)(bounds.Right * resolution.Scale),
                (float)(bounds.Bottom * resolution.Scale));
        }

        return new TextureLayout
        {
            Patches = layout.Patches,
            TexelsPerWorldUnit = layout.TexelsPerWorldUnit * resolution.Scale,
            BaselineTexelsPerWorldUnit = layout.BaselineTexelsPerWorldUnit * resolution.Scale,
            VegetationChartCount = layout.VegetationChartCount,
            MinimumAtlasSize = resolution.MinimumSize,
            GutterPixels = resolution.Gutter
        };
    }

    private IReadOnlyList<TexturePatch> CopyPatchGeometry(IReadOnlyList<TexturePatch> patches)
    {
        return patches.Select(patch =>
        {
            var copy = new TexturePatch { Bounds = patch.Bounds, Inferred = patch.Inferred, Vegetation = patch.Vegetation };
            copy.Faces.AddRange(patch.Faces);
            copy.Triangles.AddRange(patch.Triangles);
            foreach (var entry in patch.SourceVertices)
            {
                copy.SourceVertices.Add(entry.Key, entry.Value);
            }

            foreach (var entry in patch.Coordinates)
            {
                copy.Coordinates.Add(entry.Key, (double[])entry.Value.Clone());
            }

            return copy;
        }).ToArray();
    }
}
