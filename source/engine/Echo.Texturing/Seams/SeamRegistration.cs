using Echo.Geometry;
using Echo.Models;
using Echo.Texturing.Rasterization;
using SkiaSharp;

namespace Echo.Texturing.Seams;

// Estimate a displacement at each (welded vertex, photograph). The UV
// layout and camera calibration stay fixed. Only the bake coordinates move.
internal sealed class SeamRegistration
{
    private bool fitParallax;
    private readonly Dictionary<int, SeamFrame> frames = [];
    private readonly Dictionary<int, SeamPatch> patches = [];

    public void Capture(int node, int vertex, V3 point, CameraProjector camera,
        ReadOnlySpan<SKColor> pixels, int width, int height, TextureSkyGuard? guard)
    {
        if (!frames.TryGetValue(vertex, out var frame) || patches.ContainsKey(node))
        {
            return;
        }

        var patch = new SeamPatch();
        if (patch.Capture(camera, point, frame.U, frame.V, pixels, width, height, guard))
        {
            patches.Add(node, patch);
        }
    }

    public void Prepare(Surface mesh, List<TextureSeamNode> nodes, int[] corners,
        string[] imageIds, ProjectData project, ReconstructionScene scene, CancellationToken cancellation)
    {
        fitParallax = project.Settings.MeshBoundaryTrim.UsesSubjectField();
        var cameras = scene.Cameras.ToDictionary(camera => camera.ImageId);
        var photos = project.Images.ToDictionary(photo => photo.Id);
        var projections = imageIds.Select(id => id.Length == 0 ? null : new CameraProjector(photos[id], cameras[id])).ToArray();
        var edgeVertices = new HashSet<int>();
        var seen = new HashSet<int>();
        foreach (var node in nodes)
        {
            if (!seen.Add(node.Vertex))
            {
                edgeVertices.Add(node.Vertex);
            }
        }

        Span<V3> points = stackalloc V3[3];
        Span<V3> projected = stackalloc V3[3];
        for (var face = 0; face < mesh.Faces.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            var image = nodes[corners[3 * face]].Image;
            if (projections[image] is not { } camera)
            {
                continue;
            }

            var indices = mesh.Faces[face];
            for (var j = 0; j < 3; j++)
            {
                points[j] = new V3(mesh.Vertices[indices[j]]);
                projected[j] = camera.Project(points[j]) ?? default;
            }

            var a = projected[1] - projected[0];
            var b = projected[2] - projected[0];
            var span = Math.Max(a.Length, Math.Max(b.Length, (a - b).Length));
            var altitude = Math.Abs(a.X * b.Y - a.Y * b.X) / Math.Max(span, 1e-10);
            var normal = (points[1] - points[0]).Cross(points[2] - points[0]).Unit;
            var photo = photos[imageIds[image]];
            var focal = CameraGeometry.Focal(photo, cameras[imageIds[image]]);
            for (var j = 0; j < 3; j++)
            {
                var node = nodes[corners[3 * face + j]];
                var p = projected[j];
                var margin = Math.Min(Math.Min(p.X, photo.Width - 1 - p.X), Math.Min(p.Y, photo.Height - 1 - p.Y));
                // Bound all three corner shifts by the smallest projected
                // altitude so a correction cannot reverse a triangle.
                node.Limit = Math.Min(node.Limit, Math.Max(0, Math.Min(.18 * altitude, margin)));
                if (!edgeVertices.Contains(node.Vertex) || frames.ContainsKey(node.Vertex))
                {
                    continue;
                }

                var step = 1.5 * p.Z / focal;
                var u = (points[(j + 1) % 3] - points[j]).Unit;
                frames.Add(node.Vertex, new SeamFrame(u * step, normal.Cross(u) * step));
            }
        }
    }

    public V3[] Solve(List<TextureSeamNode> nodes, List<TextureSeamLink> links, int[] corners,
        CancellationToken cancellation)
    {
        var targets = new V3[nodes.Count];
        var weights = new int[nodes.Count];
        var matches = 0;
        foreach (var link in links)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!patches.TryGetValue(link.First, out var first) || !patches.TryGetValue(link.Second, out var second))
            {
                continue;
            }

            if (first.Match(second) is not { } delta)
            {
                continue;
            }

            var shift = fitParallax ? first.ParallaxCentre(second, delta) : default;
            targets[link.First] += first.Project(shift - delta * .5);
            targets[link.Second] += second.Project(shift + delta * .5);
            weights[link.First]++;
            weights[link.Second]++;
            matches++;
        }

        if (matches == 0)
        {
            return [];
        }

        // Screened graph Laplacian. Neighbours belong to the same photo,
        // with a weak zero prior to anchor unsupported fragment interiors.
        patches.Clear();
        frames.Clear();
        var current = new V3[nodes.Count];
        var next = new V3[nodes.Count];
        for (var pass = 0; pass < 16; pass++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                var sum = targets[i] * 6;
                foreach (var other in node.Neighbours)
                {
                    sum += current[other];
                }

                var value = sum / (6 * weights[i] + node.Neighbours.Count + .5);
                var length = value.Length;
                next[i] = length > node.Limit ? value * (node.Limit / length) : value;
            }

            (current, next) = (next, current);
        }

        return Array.ConvertAll(corners, index => current[index]);
    }
}
