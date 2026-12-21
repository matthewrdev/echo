using Echo.Meshing.Photographs;
using Echo.Texturing.Charts;

namespace Echo.Texturing.Adaptive;

internal sealed class ChartAllocation
{
    // The low two bits identify inferred and vegetation charts. Adaptive
    // layouts have no painted priorities, so use a separate priority band.
    internal const int DetailedGroup = 4;
    internal const double DetailFloor = 2.5;

    private readonly ChartSurface surface;
    private readonly int[] groups;
    private readonly BinaryCut cut;
    private readonly bool[] selected;

    public ChartAllocation(ChartSurface surface, int[] groups)
    {
        this.surface = surface;
        this.groups = groups;
        // Both cuts fit two arcs per unary term and two per shared edge.
        cut = new BinaryCut(surface.Count, arcCapacity: checked(5 * surface.Count));
        selected = new bool[surface.Count];
    }

    public void Refine(bool[] inferred, double[] weights, double seamFraction,
        TextureChartDiagnostics diagnostics, CancellationToken cancellation)
    {
        var fullArea = RefineCompletion(inferred, diagnostics, cancellation);
        if (fullArea > 0 && weights.Any(weight => weight > DetailFloor))
        {
            // Estimate the width of both gutters at half atlas occupancy.
            var seamWidth = seamFraction * Math.Sqrt(2 * fullArea);
            cut.Reset(surface.Count);
            ProtectDetail(weights, seamWidth, cancellation);
        }
    }

    // Only faces that already had a reduced photographic allocation can
    // remain reduced. Never demote an originally full-density photograph.
    private double RefineCompletion(bool[] inferred, TextureChartDiagnostics diagnostics, CancellationToken cancellation)
    {
        for (var face = 0; face < surface.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            var area = surface.Areas[face];
            var protectedFace = !inferred[face] && groups[face] == 0;
            var penalty = 0d;
            for (var edge = 3 * face; edge < 3 * face + 3; edge++)
            {
                var other = surface.Neighbours[edge];
                var cost = 1.1 * surface.Lengths[edge];
                penalty += cost;
                if (other > face)
                {
                    cut.Pair(face, other, cost, cost);
                }
            }

            // More expensive than cutting every incident link, at any scale.
            var photoCost = protectedFace ? penalty + 1 : area;
            cut.Unary(face, 0, inferred[face] ? -area : photoCost);
        }

        cut.Solve(selected, cancellation);
        for (var face = 0; face < groups.Length; face++)
        {
            groups[face] = selected[face] ? 1 : 0;
        }

        var components = surface.Components(groups, cancellation);
        var areas = new double[groups.Length];
        for (var face = 0; face < groups.Length; face++)
        {
            areas[components.Find(face)] += surface.Areas[face];
        }

        diagnostics.PromotedInferredFaces = 0;
        diagnostics.PromotedInferredArea = 0;
        var fullArea = 0d;
        for (var face = 0; face < groups.Length; face++)
        {
            if (areas[components.Find(face)] < 20)
            {
                groups[face] = 0;
            }

            if (groups[face] != 0)
            {
                continue;
            }

            fullArea += surface.Areas[face];
            if (inferred[face])
            {
                diagnostics.PromotedInferredFaces++;
                diagnostics.PromotedInferredArea += surface.Areas[face];
            }
        }

        return fullArea;
    }

    private void ProtectDetail(double[] weights, double seamWidth, CancellationToken cancellation)
    {
        // A chart shares one scale. Keep coherent areas in the top quarter
        // of the 1–3 detail range from being averaged into a low-detail chart.
        // Charge for new seams so isolated high scores don't create islands.
        for (var face = 0; face < surface.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (groups[face] != 0)
            {
                continue;
            }

            cut.Unary(face, 0, (DetailFloor - weights[face]) * surface.Areas[face]);
            for (var edge = 3 * face; edge < 3 * face + 3; edge++)
            {
                var other = surface.Neighbours[edge];
                if (other > face && groups[other] == 0)
                {
                    var cost = seamWidth * surface.Lengths[edge];
                    cut.Pair(face, other, cost, cost);
                }
            }
        }

        cut.Solve(selected, cancellation);
        for (var face = 0; face < groups.Length; face++)
        {
            if (selected[face] && groups[face] == 0)
            {
                groups[face] = DetailedGroup;
            }
        }
    }
}
