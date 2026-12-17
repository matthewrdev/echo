using System.Collections;
using Echo.Geometry;
using Echo.Meshing;
using Echo.Meshing.Geometry;
using Echo.Models;
using SkiaSharp;

namespace Echo.Texturing.Rasterization;

// One bake's bounded working state. Source images are decoded once per stroke,
// and shared UV edges never compound a stroke's strength.
internal sealed class TextureRestorationPass
{
    private readonly Surface mesh;
    private readonly SurfaceGeometryReader geometry;
    private readonly TextureResult texture;
    private readonly IReadOnlyDictionary<string, RestorationPhoto> photos;
    private readonly IMeshRaycaster rays;
    private readonly RestorationImageCache images;
    private readonly IReadOnlyDictionary<string, LensFlareField> flare;
    private readonly CancellationToken cancellation;
    private readonly BitArray touched;

    public TextureRestorationPass(Surface mesh, TextureResult texture,
        IReadOnlyDictionary<string, RestorationPhoto> photos, IMeshRaycaster rays, RestorationImageCache images,
        IReadOnlyDictionary<string, LensFlareField> flare, CancellationToken cancellation)
    {
        this.mesh = mesh;
        geometry = new SurfaceGeometryReader(mesh);
        this.texture = texture;
        this.photos = photos;
        this.rays = rays;
        this.images = images;
        this.flare = flare;
        this.cancellation = cancellation;
        touched = new BitArray(checked(texture.Size * texture.Size));
    }

    public long RestoredTexels
    {
        get; private set;
    }
    public long FlareTexels
    {
        get; private set;
    }

    public void CorrectFlare(Span<SKColor> pixels)
    {
        if (flare.Count == 0)
        {
            return;
        }

        touched.SetAll(false);
        var groups = Enumerable.Range(0, mesh.Faces.Count).GroupBy(index => mesh.SourceImages[index]);
        foreach (var group in groups)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!flare.ContainsKey(group.Key) || !photos.TryGetValue(group.Key, out var photo))
            {
                continue;
            }

            using var image = new RestorationPixels(images.Get(photo), photo);
            foreach (var index in group)
            {
                cancellation.ThrowIfCancellationRequested();
                CorrectTriangle(photo, image, new RestorationTriangle(geometry, texture, index), pixels);
            }
        }
    }

    private void CorrectTriangle(RestorationPhoto photo, in RestorationPixels image, RestorationTriangle triangle, Span<SKColor> pixels)
    {
        for (var y = triangle.Top; y <= triangle.Bottom; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var x = triangle.Left; x <= triangle.Right; x++)
            {
                var offset = y * texture.Size + x;
                if (touched[offset] || !triangle.TryPoint(x + .5, y + .5, out var point))
                {
                    continue;
                }

                var previous = pixels[offset];
                var projected = photo.Projector.Project(point);
                if (previous.Alpha == 0 || !photo.Inside(projected))
                {
                    continue;
                }

                var source = image.Colour(projected!.Value);
                if (Math.Max(source.X, Math.Max(source.Y, source.Z)) >= 248)
                {
                    continue;
                }

                touched[offset] = true;
                var correction = FlareOffset(photo, point);
                if (correction.X > 0)
                {
                    pixels[offset] = RestorationSampling.Pixel(new V3(previous.Red, previous.Green, previous.Blue) - correction);
                    FlareTexels++;
                }
            }
        }
    }

    public void Paint(TextureRestorationStroke stroke, Span<SKColor> pixels)
    {
        cancellation.ThrowIfCancellationRequested();
        touched.SetAll(false);
        var photo = photos[stroke.SourceImageId];
        using var image = new RestorationPixels(images.Get(photo), photo);
        for (var index = 0; index < mesh.Faces.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!Intersects(stroke, index))
            {
                continue;
            }

            var triangle = new RestorationTriangle(geometry, texture, index);
            PaintTriangle(stroke, photo, image, triangle, pixels);
        }
    }

    private void PaintTriangle(TextureRestorationStroke stroke, RestorationPhoto photo, in RestorationPixels image,
        RestorationTriangle triangle, Span<SKColor> pixels)
    {
        for (var y = triangle.Top; y <= triangle.Bottom; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var x = triangle.Left; x <= triangle.Right; x++)
            {
                var offset = y * texture.Size + x;
                if (touched[offset] || !triangle.TryPoint(x + .5, y + .5, out var point))
                {
                    continue;
                }

                var influence = TextureRestorationBrush.Influence(stroke, point);
                if (pixels[offset].Alpha == 0 || influence <= 0)
                {
                    continue;
                }

                var projected = photo.Projector.Project(point);
                var usable = photo.Inside(projected) && photo.Score(point, triangle.Normal) > 0;
                if (!usable || !RestorationSampling.Visible(photo, point, rays))
                {
                    continue;
                }

                touched[offset] = true;
                var source = image.Colour(projected!.Value);
                if (Math.Max(source.X, Math.Max(source.Y, source.Z)) < 248)
                {
                    source -= FlareOffset(photo, point);
                }

                var previous = pixels[offset];
                var colour = new V3(previous.Red, previous.Green, previous.Blue);
                pixels[offset] = RestorationSampling.Pixel(colour + (source - colour) * influence);
                RestoredTexels++;
            }
        }
    }

    private bool Intersects(TextureRestorationStroke stroke, int index)
    {
        var face = geometry.Face(index);
        var a = geometry.Vertex(face[0]);
        var b = geometry.Vertex(face[1]);
        var c = geometry.Vertex(face[2]);
        var centre = (a + b + c) / 3;
        var radius = Math.Max((a - centre).Length, Math.Max((b - centre).Length, (c - centre).Length));
        return stroke.Samples.Any(sample => (new V3(sample.Centre) - centre).Length <= sample.Radius + radius);
    }

    private V3 FlareOffset(RestorationPhoto photo, V3 point)
    {
        if (!flare.TryGetValue(photo.Photo.Id, out var field))
        {
            return default;
        }

        var projected = photo.Projector.Project(point);
        return projected is V3 p ? field.At(p.X / photo.Photo.Width, p.Y / photo.Photo.Height) : default;
    }
}
