using Echo.Models;
using Echo.Resources;
using Echo.Storage.Resources;
using Echo.Texturing.Charts;
using Echo.Texturing.Layout;

namespace Echo.Texturing.Adaptive;

internal static class AdaptiveCharts
{
    public static List<List<int>> Partition(TextureChartGeometry geometry, ProjectData project, ReconstructionScene scene,
        bool[] inferred, int[] groups, TextureChartDiagnostics diagnostics, WorkBuffers? work,
        CancellationToken cancellation, Action<string>? progress, out double[] weights)
    {
        var bytes = AdaptiveTexturePolicy.ScratchBytes(project, geometry.Surface.Faces.Count);
        using var lease = work?.Resources?.Acquire(new ResourceRequest("Adaptive UV layout", 1, bytes, 1), cancellation);
        var surface = new ChartSurface(geometry, cancellation);
        progress?.Invoke("Estimating photographic detail and visibility for adaptive UV charts…");
        weights = ChartDetail.Measure(surface, geometry.Surface.SourceImages, inferred, project, scene, cancellation);
        var settings = project.Settings;
        var resolution = new TextureResolutionPlan(settings.TextureSize, settings.TextureGutter, settings.TexturePackingDivisor);
        var seamFraction = 2d * resolution.Gutter / settings.TextureSize;
        new ChartAllocation(surface, groups).Refine(inferred, weights, seamFraction, diagnostics, cancellation);

        progress?.Invoke("Growing UV regions along the surface and refining seams at creases…");
        var curvature = new ChartCurvature(surface, cancellation);
        var initial = ChartVoronoi.Partition(surface, curvature, cancellation);
        var labels = new ChartBoundaryCut(surface, curvature, initial).Refine(cancellation);
        return ConnectedParts(surface, labels, groups, cancellation);
    }

    internal static List<List<int>> ConnectedParts(ChartSurface surface, int[] labels, int[] groups,
        CancellationToken cancellation)
    {
        var visited = new bool[labels.Length];
        var parts = new List<List<int>>();
        for (var start = 0; start < labels.Length; start++)
        {
            if (visited[start])
            {
                continue;
            }

            // Use the output list as a FIFO. Mark on discovery so a face
            // reached from two neighbours keeps its first place in the walk.
            var part = new List<int> { start };
            visited[start] = true;
            for (var index = 0; index < part.Count; index++)
            {
                cancellation.ThrowIfCancellationRequested();
                var first = part[index] * 3;
                for (var edge = first; edge < first + 3; edge++)
                {
                    var other = surface.Neighbours[edge];
                    if (other < 0 || visited[other])
                    {
                        continue;
                    }

                    if (labels[other] == labels[start] && groups[other] == groups[start])
                    {
                        visited[other] = true;
                        part.Add(other);
                    }
                }
            }

            parts.Add(part);
        }

        // Preserve first-seen partition order, grouping only the component
        // starts instead of materialising and hashing every face again.
        return parts.GroupBy(part => new { Region = labels[part[0]], Group = groups[part[0]] })
            .SelectMany(partition => partition).ToList();
    }
}
