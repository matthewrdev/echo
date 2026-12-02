using Echo.Texturing.Rasterization;
using Echo.Geometry;
using Echo.Meshing;
using Echo.Models;
using Echo.Projects;

namespace Echo.Tests;

public sealed class ReferenceLensFlareEstimator : ILensFlareEstimator
{
    public Dictionary<string, LensFlareField> Estimate(IProjectPaths store, Surface mesh,
        IReadOnlyDictionary<string, RestorationPhoto> photos, IMeshRaycaster rays, CancellationToken cancellation)
    {
        var fields = photos.ToDictionary(pair => pair.Key, _ => new LensFlareField());
        using var images = new RestorationImageCache(store, 512);
        var stride = Math.Max(1, mesh.Faces.Count / 24000);
        for (var index = 0; index < mesh.Faces.Count; index += stride)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!photos.TryGetValue(mesh.SourceImages[index], out var source))
            {
                continue;
            }

            var face = mesh.Faces[index];
            var a = new V3(mesh.Vertices[face[0]]);
            var b = new V3(mesh.Vertices[face[1]]);
            var c = new V3(mesh.Vertices[face[2]]);
            var point = (a + b + c) / 3;
            var normal = (b - a).Cross(c - a).Unit;
            var projected = source.Projector.Project(point);
            if (!source.Inside(projected) || !RestorationSampling.Visible(source, point, rays))
            {
                continue;
            }

            var sourceImage = images.Get(source);
            var colour = RestorationSampling.Colour(sourceImage, source, projected!.Value);
            var contrast = RestorationSampling.Contrast(sourceImage, source, projected.Value);
            var sourceScore = source.Score(point, normal);
            var references = photos.Values.Where(photo => photo.Photo.Id != source.Photo.Id)
                .Where(photo => photo.Score(point, normal) >= sourceScore * .5)
                .OrderByDescending(photo => photo.Score(point, normal)).Take(4);
            var evidence = new List<V3>();
            foreach (var reference in references)
            {
                var target = reference.Projector.Project(point);
                var similarView = (source.Centre - point).Unit.Dot((reference.Centre - point).Unit) > .85;
                if (!similarView || !reference.Inside(target) || !RestorationSampling.Visible(reference, point, rays))
                {
                    continue;
                }

                var image = images.Get(reference);
                var value = LensFlareEvidence.Measure(colour, RestorationSampling.Colour(image, reference, target!.Value),
                    contrast, RestorationSampling.Contrast(image, reference, target.Value));
                evidence.Add(value);
            }

            // Two independent photographs must agree that a wash is present.
            var positive = evidence.Where(value => value.X > 0).ToArray();
            var correction = positive.Length >= 2 && positive.Length > evidence.Count / 2
                ? positive.OrderBy(value => value.Length).First() : default;
            fields[source.Photo.Id].Observe(projected.Value.X / source.Photo.Width, projected.Value.Y / source.Photo.Height, correction);
        }

        foreach (var field in fields.Values)
        {
            field.Solve();
        }

        return fields;
    }
}
