using Echo.Meshing.Photographs;
using Echo.Texturing.Charts;

namespace Echo.Texturing.Adaptive;

internal static class ChartAllocation
{
    // Only faces that already had a reduced photographic allocation can
    // remain reduced. Never demote an originally full-density photograph.
    public static void Refine(ChartSurface surface, bool[] inferred, int[] groups,
        TextureChartDiagnostics diagnostics, CancellationToken cancellation)
    {
        // Two arcs per unary term and two per shared edge (at most three
        // edge incidences per triangle). Avoid growing three large arrays.
        var cut = new BinaryCut(surface.Count, arcCapacity: checked(5 * surface.Count));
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

        var reduced = new bool[surface.Count];
        cut.Solve(reduced, cancellation);
        for (var face = 0; face < groups.Length; face++)
        {
            groups[face] = reduced[face] ? 1 : 0;
        }

        var components = surface.Components(groups, cancellation);
        var areas = new double[groups.Length];
        for (var face = 0; face < groups.Length; face++)
        {
            areas[components.Find(face)] += surface.Areas[face];
        }

        diagnostics.PromotedInferredFaces = 0;
        diagnostics.PromotedInferredArea = 0;
        for (var face = 0; face < groups.Length; face++)
        {
            if (areas[components.Find(face)] < 20)
            {
                groups[face] = 0;
            }

            if (inferred[face] && groups[face] == 0)
            {
                diagnostics.PromotedInferredFaces++;
                diagnostics.PromotedInferredArea += surface.Areas[face];
            }
        }
    }
}
