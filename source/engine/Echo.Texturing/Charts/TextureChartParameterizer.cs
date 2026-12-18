using Echo.Compute;
using Echo.Models;

namespace Echo.Texturing.Charts;

internal static class TextureChartParameterizer
{
    public static TextureChartParameterization Solve(TextureChartMesh chart, CancellationToken cancellation,
        IComputeService? compute, ComputeBackend backend, TextureLinearSystem scratch, bool compactAtlas,
        TextureChartDiagnostics? diagnostics, string phase, bool harmonic = true)
    {
        var original = SolveMaps(chart, cancellation, compute, backend, scratch, compactAtlas, diagnostics, phase, harmonic, "");
        if (original.Accepted)
        {
            return original;
        }

        var dart = chart.BoundaryLoops.Length == 1;
        var cut = dart ? TextureChartCutter.CutDistortion(chart, original.Coordinates, cancellation)
            : TextureChartCutter.Cut(chart, cancellation);
        if (cut != null)
        {
            var opened = SolveMaps(cut, cancellation, compute, backend, scratch, compactAtlas, diagnostics, phase, harmonic, dart ? "dart-" : "cut-");
            if (opened.Accepted || opened.Coordinates != null)
            {
                // A failed opened map still locates distortion on the cut
                // domain. Keep its matching topology for the targeted split.
                return opened;
            }
        }

        return original;
    }

    private static TextureChartParameterization SolveMaps(TextureChartMesh chart, CancellationToken cancellation,
        IComputeService? compute, ComputeBackend backend, TextureLinearSystem scratch, bool compactAtlas,
        TextureChartDiagnostics? diagnostics, string phase, bool harmonic, string prefix)
    {
        // Projection is linear in chart size. Most small and gently curved
        // regions already satisfy the same fold, overlap and stretch limits,
        // so do not assemble and iterate a sparse system for those regions.
        var planar = TexturePlanarMap.Solve(chart, cancellation);
        if (TextureChartValidation.Accept(chart, planar, cancellation, compactAtlas, diagnostics, phase, prefix + "planar"))
        {
            return new TextureChartParameterization(chart, planar, true);
        }

        var conformal = TextureConformalMap.Solve(chart, cancellation, compute, backend, scratch);
        if (TextureChartValidation.Accept(chart, conformal, cancellation, compactAtlas, diagnostics, phase, prefix + "conformal"))
        {
            return new TextureChartParameterization(chart, conformal, true);
        }

        var relax = chart.Adaptive && conformal != null;
        if (relax && TextureChartRelaxation.TryRelax(chart, conformal!, cancellation, compactAtlas))
        {
            diagnostics?.Record(phase, prefix + "relax", TextureChartFailure.None, chart.Triangles.Count);
            return new TextureChartParameterization(chart, conformal, true);
        }

        if (harmonic && !chart.Adaptive)
        {
            var coordinates = TextureHarmonicMap.Solve(chart, cancellation, compute, backend);
            if (TextureChartValidation.Accept(chart, coordinates, cancellation, compactAtlas, diagnostics, phase, prefix + "harmonic"))
            {
                return new TextureChartParameterization(chart, coordinates, true);
            }
        }

        // Retain the original failed map for locating stretch and fold defects.
        return new TextureChartParameterization(chart, conformal, false);
    }
}
