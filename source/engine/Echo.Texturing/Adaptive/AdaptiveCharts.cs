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
        ChartAllocation.Refine(surface, inferred, groups, diagnostics, cancellation);

        progress?.Invoke("Growing UV regions along the surface and refining seams at creases…");
        var curvature = new ChartCurvature(surface, cancellation);
        var initial = ChartVoronoi.Partition(surface, curvature, cancellation);
        var labels = new ChartBoundaryCut(surface, curvature, initial).Refine(cancellation);
        var partitions = Enumerable.Range(0, labels.Length).GroupBy(face => labels[face] * 2 + groups[face]);
        return partitions.SelectMany(group => TextureChartRegions.ConnectedParts(geometry, group.ToList(), cancellation)).ToList();
    }
}
