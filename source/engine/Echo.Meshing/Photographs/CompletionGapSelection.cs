using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Meshing.Photographs;

// CPU completion needs only one camera per gap. Its fallback score is exactly
// density, so no lower-resolution camera can displace a verified winner.
internal static class CompletionGapSelection
{
    public static void Select(SurfaceTriangleIndex visibility, IReadOnlyList<DepthView> views, Photo[] photos,
        int[] selected, IReadOnlyList<bool>? inferredFaces, PhotographSelectionProgress reporter, CancellationToken cancellation,
        WorkBuffers? work = null)
    {
        using var batch = new SpatialCameraBatch(selected.Length, views.Count, work, direct: true);
        var stage = work?.Resources;
        using var lease = stage?.Schedule("Photographic visibility", batch.Faces.Length, 0, stage.WorkerLimit, cancellation);
        var parallel = new ParallelOptions
        {
            CancellationToken = cancellation,
            MaxDegreeOfParallelism = lease?.Allocation.Workers ?? Echo.Resources.ResourceSizing.Workers(batch.Faces.Length, minimumItems: 32)
        };
        batch.Visit(visibility, views, selected, true, inferredFaces, cancellation, count =>
        {
            Parallel.For(0, count, parallel, local =>
            {
                var face = batch.Faces[local];
                var triangle = visibility.Triangle(face);
                var area = (triangle.B - triangle.A).Cross(triangle.C - triangle.A).Length;
                var centre = (triangle.A + triangle.B + triangle.C) / 3;
                var best = 0d;
                for (var slot = batch.Offsets[local]; slot < batch.Offsets[local + 1]; slot++)
                {
                    var view = batch.Cameras[slot];
                    var camera = views[view];
                    var density = FaceViewResolution.Measure(camera, photos[view], triangle.A, triangle.B, triangle.C,
                        area, requireFullFootprint: false).Density;
                    if (!(density > best))
                    {
                        continue;
                    }

                    var score = FaceViewSelection.Score(camera, triangle.A, triangle.B, triangle.C, centre, density,
                        fallback: true, forCompletion: true);
                    if (score > 0 && !visibility.HasOccluder(camera.Centre, centre))
                    {
                        best = density;
                        selected[face] = view;
                    }
                }

                reporter.Increment();
            });
        });
    }
}
