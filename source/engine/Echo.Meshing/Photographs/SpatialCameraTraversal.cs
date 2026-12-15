using Echo.Geometry;
using Echo.Meshing.Geometry;

namespace Echo.Meshing.Photographs;

// Traverse the existing surface BVH. Descendants inherit only cameras whose
// conservative frusta intersect the parent. Reuse one list per tree level.
internal static class SpatialCameraTraversal
{
    public static void Visit(SurfaceTriangleIndex index, IReadOnlyList<DepthView> views,
        CancellationToken cancellation, Action<SurfaceSearchNode, List<int>> visit)
    {
        if (index.Nodes.Count == 0)
        {
            return;
        }

        var levels = new List<List<int>>();
        Walk(0, 0, null);

        void Walk(int slot, int depth, List<int>? parent)
        {
            cancellation.ThrowIfCancellationRequested();
            var node = index.Nodes[slot];
            if (depth == levels.Count)
            {
                levels.Add(new List<int>());
            }

            var cameras = levels[depth];
            cameras.Clear();
            var count = parent?.Count ?? views.Count;
            for (var i = 0; i < count; i++)
            {
                var view = parent == null ? i : parent[i];
                if (views[view].Projection.MaySee(node.Minimum, node.Maximum))
                {
                    cameras.Add(view);
                }
            }

            var small = node.Count <= 32 || cameras.Count <= 4;
            if (small || node.Left < 0)
            {
                visit(node, cameras);
                return;
            }

            Walk(node.Left, depth + 1, cameras);
            Walk(node.Right, depth + 1, cameras);
        }
    }
}
