using Echo.Texturing.Layout;

namespace Echo.Texturing.Charts;

/// <summary>
/// Cuts long, curving charts whose oriented bounds they barely fill. A band spanning most
/// of the atlas width leaves its empty bounding area unusable and caps the packing scale.
/// Pieces are cut across the band's long axis and keep their existing coordinates, so no
/// chart is solved again and every piece stays valid.
/// </summary>
internal static class TextureChartExtentSplitter
{
    public static List<TexturePatch> Split(TextureChartGeometry geometry, List<TexturePatch> patches,
        int atlasSize, ITextureChartOrienter orienter, CancellationToken cancellation,
        TextureChartDiagnostics? diagnostics = null)
    {
        const double expectedAtlasFill = .5;
        const double maximumAtlasFraction = .2;
        const double minimumBoundsFill = .5;
        var photographed = 0d;
        var total = 0d;
        for (var face = 0; face < geometry.Areas.Count; face++)
        {
            total += geometry.Areas[face];
            if (!string.IsNullOrEmpty(geometry.Surface.SourceImages.ElementAtOrDefault(face)))
            {
                photographed += geometry.Areas[face];
            }
        }

        var texelsPerUnit = Math.Sqrt(expectedAtlasFill * atlasSize * (double)atlasSize / (photographed > 0 ? photographed : total));
        var limit = maximumAtlasFraction * atlasSize / texelsPerUnit;
        var result = new List<TexturePatch>(patches.Count);
        var split = 0;
        foreach (var patch in patches)
        {
            cancellation.ThrowIfCancellationRequested();
            var length = Math.Max(patch.Bounds.Width, patch.Bounds.Height);
            var fill = UvArea(patch) / Math.Max(1e-12, (double)patch.Bounds.Width * patch.Bounds.Height);
            if (length <= limit || fill >= minimumBoundsFill)
            {
                result.Add(patch);
                continue;
            }

            var pieces = Cut(geometry, patch, Math.Max(limit * .5, Math.Min(patch.Bounds.Width, patch.Bounds.Height)));
            foreach (var piece in pieces)
            {
                orienter.Orient(piece);
                result.Add(piece);
            }

            split++;
        }

        if (diagnostics != null)
        {
            diagnostics.ExtentSplitCharts += split;
        }

        return result;
    }

    // Slabs across the long axis, then each slab's connected components.
    private static List<TexturePatch> Cut(TextureChartGeometry geometry, TexturePatch patch, double slab)
    {
        var horizontal = patch.Bounds.Width >= patch.Bounds.Height;
        var origin = horizontal ? patch.Bounds.Left : patch.Bounds.Top;
        var slabs = new int[patch.Faces.Count];
        for (var entry = 0; entry < patch.Faces.Count; entry++)
        {
            var triangle = patch.Triangles[entry];
            var centre = 0d;
            foreach (var key in triangle)
            {
                centre += patch.Coordinates[key][horizontal ? 0 : 1];
            }

            slabs[entry] = (int)Math.Floor((centre / 3 - origin) / slab);
        }

        var entries = new Dictionary<int, int>(patch.Faces.Count);
        for (var entry = 0; entry < patch.Faces.Count; entry++)
        {
            entries[patch.Faces[entry]] = entry;
        }

        var component = Enumerable.Repeat(-1, patch.Faces.Count).ToArray();
        var pieces = new List<TexturePatch>();
        var queue = new Queue<int>();
        for (var start = 0; start < patch.Faces.Count; start++)
        {
            if (component[start] >= 0)
            {
                continue;
            }

            var members = new List<int>();
            component[start] = pieces.Count;
            queue.Enqueue(start);
            while (queue.TryDequeue(out var entry))
            {
                members.Add(entry);
                for (var edge = 0; edge < 3; edge++)
                {
                    var adjacent = geometry.Neighbours[patch.Faces[entry] * 3 + edge];
                    var other = -1;
                    var joins = adjacent >= 0 && entries.TryGetValue(adjacent, out other)
                        && component[other] < 0 && slabs[other] == slabs[entry]
                        && SharesEdge(patch, entry, other);
                    if (joins)
                    {
                        component[other] = pieces.Count;
                        queue.Enqueue(other);
                    }
                }
            }

            pieces.Add(Piece(patch, members));
        }

        return pieces;
    }

    // Faces neighbouring in 3D are neighbours in the chart only if they share UV corners.
    private static bool SharesEdge(TexturePatch patch, int first, int second)
    {
        var shared = 0;
        foreach (var key in patch.Triangles[first])
        {
            if (Array.IndexOf(patch.Triangles[second], key) >= 0)
            {
                shared++;
            }
        }

        return shared >= 2;
    }

    private static TexturePatch Piece(TexturePatch patch, List<int> members)
    {
        var piece = new TexturePatch { Inferred = patch.Inferred, Vegetation = patch.Vegetation };
        foreach (var entry in members)
        {
            piece.Faces.Add(patch.Faces[entry]);
            piece.Triangles.Add((int[])patch.Triangles[entry].Clone());
            foreach (var key in patch.Triangles[entry])
            {
                if (!piece.Coordinates.ContainsKey(key))
                {
                    piece.Coordinates.Add(key, (double[])patch.Coordinates[key].Clone());
                    piece.SourceVertices.Add(key, patch.SourceVertex(key));
                }
            }
        }

        return piece;
    }

    private static double UvArea(TexturePatch patch)
    {
        var area = 0d;
        foreach (var triangle in patch.Triangles)
        {
            var a = patch.Coordinates[triangle[0]];
            var b = patch.Coordinates[triangle[1]];
            var c = patch.Coordinates[triangle[2]];
            area += Math.Abs((b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])) * .5;
        }

        return area;
    }
}
