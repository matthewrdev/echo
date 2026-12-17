using System.Runtime.InteropServices;
using SkiaSharp;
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
            var colour = Colour(sourceImage, source, projected!.Value);
            var contrast = Contrast(sourceImage, source, projected.Value);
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
                var value = LensFlareEvidence.Measure(colour, Colour(image, reference, target!.Value),
                    contrast, Contrast(image, reference, target.Value));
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

    private V3 Colour(SKBitmap bitmap, RestorationPhoto photo, V3 projected)
    {
        var pixels = MemoryMarshal.Cast<byte, SKColor>(bitmap.GetPixelSpan());
        var colour = TextureSampling.Bilinear(pixels, bitmap.Width, bitmap.Height,
            projected.X * bitmap.Width / photo.Photo.Width, projected.Y * bitmap.Height / photo.Photo.Height);
        return new V3(colour.Red, colour.Green, colour.Blue);
    }

    private double Contrast(SKBitmap bitmap, RestorationPhoto photo, V3 projected)
    {
        var dx = 2.0 * photo.Photo.Width / bitmap.Width;
        var dy = 2.0 * photo.Photo.Height / bitmap.Height;
        var horizontal = Colour(bitmap, photo, projected + new V3(dx, 0, 0)) - Colour(bitmap, photo, projected - new V3(dx, 0, 0));
        var vertical = Colour(bitmap, photo, projected + new V3(0, dy, 0)) - Colour(bitmap, photo, projected - new V3(0, dy, 0));
        return Math.Abs(RestorationSampling.Luminance(horizontal)) + Math.Abs(RestorationSampling.Luminance(vertical));
    }
}
