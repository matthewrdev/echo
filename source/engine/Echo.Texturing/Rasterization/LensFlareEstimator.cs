using Echo.Geometry;
using Echo.Meshing;
using Echo.Models;
using Echo.Projects;

namespace Echo.Texturing.Rasterization;

public sealed class LensFlareEstimator : ILensFlareEstimator
{
    public Dictionary<string, LensFlareField> Estimate(IProjectPaths store, Surface mesh,
        IReadOnlyDictionary<string, RestorationPhoto> photos, IMeshRaycaster rays, CancellationToken cancellation)
    {
        var fields = photos.ToDictionary(pair => pair.Key, _ => new LensFlareField());
        using var images = new RestorationImageCache(store, 512);
        var references = new RestorationPhoto[4];
        var scores = new double[4];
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

            V3 colour;
            double contrast;
            using (var sourceImage = new RestorationPixels(images.Get(source), source))
            {
                colour = sourceImage.Colour(projected!.Value);
                contrast = sourceImage.Contrast(projected.Value);
            }

            var sourceScore = source.Score(point, normal);
            var referenceCount = LensFlareReferenceSelector.Select(photos.Values, source, point, normal, sourceScore, references, scores);
            var evidenceCount = 0;
            var positiveCount = 0;
            var correction = default(V3);
            var smallestLength = 0d;
            for (var referenceIndex = 0; referenceIndex < referenceCount; referenceIndex++)
            {
                var reference = references[referenceIndex];
                var target = reference.Projector.Project(point);
                var similarView = (source.Centre - point).Unit.Dot((reference.Centre - point).Unit) > .85;
                if (!similarView || !reference.Inside(target) || !RestorationSampling.Visible(reference, point, rays))
                {
                    continue;
                }

                using var image = new RestorationPixels(images.Get(reference), reference);
                var value = LensFlareEvidence.Measure(colour, image.Colour(target!.Value), contrast, image.Contrast(target.Value));
                evidenceCount++;
                if (value.X > 0)
                {
                    var length = value.Length;
                    if (positiveCount == 0 || length.CompareTo(smallestLength) < 0)
                    {
                        correction = value;
                        smallestLength = length;
                    }

                    positiveCount++;
                }
            }

            // Two independent photographs must agree that a wash is present.
            if (positiveCount < 2 || positiveCount <= evidenceCount / 2)
            {
                correction = default;
            }

            fields[source.Photo.Id].Observe(projected.Value.X / source.Photo.Width, projected.Value.Y / source.Photo.Height, correction);
        }

        foreach (var field in fields.Values)
        {
            field.Solve();
        }

        return fields;
    }
}
