using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.SceneSemantics;

namespace Echo.Meshing.Repair;

internal sealed class VegetationCompletionEvidence
{
    private readonly IReadOnlyList<DepthView> views;
    private readonly IReadOnlyDictionary<string, Photo> photos;
    private readonly IReadOnlyDictionary<string, SemanticMap> semantics;
    private readonly SurfaceTriangleIndex visibility;
    private readonly double depthTolerance;

    public VegetationCompletionEvidence(IReadOnlyList<DepthView> views, IReadOnlyDictionary<string, Photo> photos,
        IReadOnlyDictionary<string, SemanticMap> semantics, SurfaceTriangleIndex visibility, double depthTolerance)
    {
        this.views = views;
        this.photos = photos;
        this.semantics = semantics;
        this.visibility = visibility;
        this.depthTolerance = depthTolerance;
    }

    public bool Accepts(SurfaceTriangle triangle)
    {
        return Supported((triangle.A + triangle.B + triangle.C) / 3)
            && Supported((triangle.A + triangle.B) * .5)
            && Supported((triangle.B + triangle.C) * .5)
            && Supported((triangle.C + triangle.A) * .5);
    }

    public bool Supported(V3 point)
    {
        var confirmed = 0;
        foreach (var view in views)
        {
            if (!semantics.TryGetValue(view.Map.ImageId, out var map))
            {
                continue;
            }

            var projection = view.Projection.Project(point);
            if (!projection.HasValue)
            {
                continue;
            }

            var photo = photos[view.Map.ImageId];
            var u = projection.Value.X / photo.Width;
            var v = projection.Value.Y / photo.Height;
            var inside = u > 0 && u < 1 && v > 0 && v < 1;
            if (!inside)
            {
                continue;
            }

            var difference = view.Difference(point);
            // Stereo can see ground through leaves. Visible vegetation in two
            // photographs can cover that bounded canopy gap, but a nearer
            // measured occluder must never lend its labels to a hidden patch.
            if (double.IsFinite(difference) && difference < -depthTolerance)
            {
                continue;
            }

            var rock = SemanticProbabilities.ConservativeSample(map, map.RockSamples, u, v);
            var sky = map.SkySamples.Count == map.Width * map.Height
                ? SemanticProbabilities.ConservativeSample(map, map.SkySamples, u, v) : 0;
            var vegetation = SemanticProbabilities.ConservativeSample(map, map.VegetationSamples, u, v);
            var informative = rock >= .5 || sky >= .5 || vegetation >= .75;
            if (!informative || visibility.HasOccluder(view.Centre, point))
            {
                continue;
            }

            if (rock >= .5 || sky >= .5)
            {
                return false;
            }

            if (vegetation >= .75 && rock < .2)
            {
                confirmed++;
            }
        }

        return confirmed >= 2;
    }
}
