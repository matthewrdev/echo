namespace Echo.Texturing.Charts;

internal static class TextureAllocationGroups
{
    public static bool[] Create(TextureChartGeometry geometry, IReadOnlyList<bool> inferred,
        TextureChartDiagnostics diagnostics, CancellationToken cancellation)
    {
        var groups = inferred.ToArray();
        var photographedArea = 0d;
        for (var face = 0; face < groups.Length; face++)
        {
            if (!inferred[face])
            {
                photographedArea += geometry.Areas[face];
            }
        }

        // Only spend a bounded amount of extra full-density surface area. Colour
        // provenance stays untouched; large unphotographed regions remain separate.
        var remainingArea = photographedArea * .025;
        var visited = new bool[groups.Length];
        var pending = new Queue<int>();
        var candidates = new List<TextureAllocationRegion>();
        for (var seed = 0; seed < groups.Length; seed++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!inferred[seed] || visited[seed])
            {
                continue;
            }

            var faces = new List<int>();
            var area = 0d;
            var touchesPhotograph = false;
            visited[seed] = true;
            pending.Enqueue(seed);
            while (pending.TryDequeue(out var face))
            {
                cancellation.ThrowIfCancellationRequested();
                faces.Add(face);
                area += geometry.Areas[face];
                for (var edge = 0; edge < 3; edge++)
                {
                    var adjacent = geometry.Neighbours[face * 3 + edge];
                    if (adjacent < 0)
                    {
                        continue;
                    }

                    if (!inferred[adjacent])
                    {
                        touchesPhotograph = true;
                    }
                    else if (!visited[adjacent])
                    {
                        visited[adjacent] = true;
                        pending.Enqueue(adjacent);
                    }
                }
            }

            if (touchesPhotograph && area <= remainingArea)
            {
                candidates.Add(new TextureAllocationRegion(faces, area));
            }
        }

        foreach (var region in candidates.OrderBy(region => region.Area).ThenBy(region => region.Faces[0]))
        {
            cancellation.ThrowIfCancellationRequested();
            if (region.Area > remainingArea)
            {
                break;
            }

            remainingArea -= region.Area;
            diagnostics.PromotedInferredFaces += region.Faces.Count;
            diagnostics.PromotedInferredArea += region.Area;
            foreach (var face in region.Faces)
            {
                groups[face] = false;
            }
        }

        return groups;
    }
}
