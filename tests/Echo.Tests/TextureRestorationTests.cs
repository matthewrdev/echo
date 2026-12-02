using System.Text.Json;
using Echo.Cli;
using Echo.Cli.Commands.Processing;
using Echo.Export;
using Echo.Geometry;
using Echo.Imaging;
using Echo.Models;
using Echo.Meshing;
using Echo.Projects;
using Echo.Texturing;
using Echo.Texturing.Rasterization;
using SkiaSharp;

namespace Echo.Tests;

public sealed class TextureRestorationTests
{
    private readonly ITexturePhotoRestorer restorer;
    private readonly IProjectStoreFactory stores;
    private readonly IRasterImageService images;
    private readonly IArgumentParser parser;
    private readonly IGlbWriter glb;
    private readonly ILensFlareEstimator flareEstimator;
    private readonly IMeshRaycasterFactory raycasters;

    public TextureRestorationTests(ITexturePhotoRestorer restorer, IProjectStoreFactory stores,
        IRasterImageService images, IArgumentParser parser, IGlbWriter glb, ILensFlareEstimator flareEstimator, IMeshRaycasterFactory raycasters)
    {
        this.restorer = restorer;
        this.stores = stores;
        this.images = images;
        this.parser = parser;
        this.glb = glb;
        this.flareEstimator = flareEstimator;
        this.raycasters = raycasters;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Restoration projects retain old defaults and round-trip binary settings and immutable snapshots", Persistence);
        tests.Run("Photo restoration respects strength, visibility, image bounds, cancellation and unchanged off pixels", Projection);
        tests.Run("Lens flare processing estimates a wash from registered overlapping photographs", OverlapFlare);
        tests.Run("Lens flare needs repeated neutral wash evidence and preserves clipped or unsupported areas", Flare);
    }

    private void Persistence()
    {
        var folder = Path.Combine(Path.GetTempPath(), "echo-restoration-store-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = stores.Open(folder);
            store.Init("Restoration");
            var original = store.Load();
            Check(!original.Settings.TextureCorrectLensFlare && original.Settings.TextureRestoration == null, "Off by default");
            var legacy = File.ReadAllBytes(store.PathFor("project.bin"));
            store.Edit(project =>
            {
                project.Settings.TextureRestoration = Painting();
                project.Settings.TextureCorrectLensFlare = true;
            });
            var saved = store.Load();
            Check(saved.Settings.TextureCorrectLensFlare, "Flare flag survives binary persistence");
            Check(saved.Settings.TextureRestoration!.Strokes[0].SourceImageId == "clean", "Strokes survive binary persistence");
            Check(saved.Settings.LodTriangleBudgets == null, "An absent LOD budget remains absent");
            var json = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(saved.Settings))!;
            Check(json.TextureRestoration!.Strokes[0].Strength == .5, "JSON contract round trips");
            Check(original.Settings.TextureRestoration == null, "Previous snapshot is untouched");
            var oldPath = Path.Combine(folder, "legacy.bin");
            File.WriteAllBytes(oldPath, legacy);
            Check(!new ProjectSnapshotCodec().Read(oldPath).Settings.TextureCorrectLensFlare, "Legacy snapshots remain readable");
            Expect<EchoException>(() => json.TextureRestoration.ValidateAlignment("another-alignment"));
            json.TextureRestoration.Strokes[0].Strength = double.NaN;
            Expect<EchoException>(json.Validate);
            var options = TextureRunOptionParser.Parse(parser.Parse(["run", "start", "--lens-flare-correction", "on"]))!;
            options.Apply(original.Settings);
            Check(original.Settings.TextureCorrectLensFlare, "CLI opt-in applies");
            options = TextureRunOptionParser.Parse(parser.Parse(["run", "start", "--lens-flare-correction", "off"]))!;
            options.Apply(original.Settings);
            Check(!original.Settings.TextureCorrectLensFlare, "CLI can explicitly disable correction");
            Expect<EchoException>(() => TextureRunOptionParser.Parse(parser.Parse(["run", "start", "--lens-flare-correction", "maybe"])));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private void Projection()
    {
        var folder = Path.Combine(Path.GetTempPath(), "echo-restoration-projection-" + Guid.NewGuid().ToString("N"));
        var store = stores.Open(folder);
        store.Init("Projection");
        try
        {
            using var source = new SKBitmap(64, 64);
            source.Erase(new SKColor(80, 120, 160));
            images.Save(source, store.PathFor("clean.png"), SKEncodedImageFormat.Png);
            var bytes = File.ReadAllBytes(store.PathFor("clean.png"));
            var project = new ProjectData
            {
                Images = [new Photo { Id = "clean", Source = "clean.png", Width = 64, Height = 64, FocalPixels = 32 }]
            };
            var scene = new ReconstructionScene { Cameras = [new CameraPose { ImageId = "clean" }] };
            var mesh = new Surface
            {
                Vertices = [[-1, -1, 4], [1, -1, 4], [-1, 1, 4]],
                Faces = [[0, 1, 2]],
                SourceImages = ["old"]
            };
            var texture = new TextureResult { Size = 32, Uvs = [[0, 0], [1, 0], [0, 1]] };
            var baseline = Enumerable.Repeat(new SKColor(200, 200, 200), 32 * 32).ToArray();
            var pixels = baseline.ToArray();
            restorer.Apply(store, project, scene, mesh, texture, pixels, default, null);
            Check(pixels.SequenceEqual(baseline), "Disabled pass is byte identical");
            project.Settings.TextureRestoration = Painting();
            var stroke = project.Settings.TextureRestoration.Strokes[0];
            stroke.Samples = [new TextureBrushSample { Centre = [0, 0, 4], Normal = [0, 0, 1], Radius = 8, Depth = 1 }];
            restorer.Apply(store, project, scene, mesh, texture, pixels, default, null);
            Check(pixels[8 * 32 + 8] == new SKColor(140, 160, 180), "Half-strength restores the selected source exactly");
            Check(pixels[31 * 32 + 31] == baseline[0], "Pixels outside the face remain unchanged");
            stroke.Samples.Add(stroke.Samples[0]);
            var repeated = baseline.ToArray();
            restorer.Apply(store, project, scene, mesh, texture, repeated, default, null);
            Check(repeated.SequenceEqual(pixels), "Overlapping stamps do not amplify a stroke");
            Check(File.ReadAllBytes(store.PathFor("clean.png")).SequenceEqual(bytes), "Original photograph remains unchanged");
            mesh.Vertices.Add([1, 1, 4]);
            mesh.Faces.Add([1, 3, 2]);
            mesh.SourceImages.Add("clean");
            texture.Uvs.Add([1, 1]);
            var square = baseline.ToArray();
            restorer.Apply(store, project, scene, mesh, texture, square, default, null);
            Check(square.All(pixel => pixel == new SKColor(140, 160, 180)), "Shared UV triangle edges receive the stroke strength only once");
            mesh.Vertices.RemoveAt(3);
            mesh.Faces.RemoveAt(1);
            mesh.SourceImages.RemoveAt(1);
            texture.Uvs.RemoveAt(3);
            Expect<OperationCanceledException>(() => restorer.Apply(store, project, scene, mesh, texture, repeated, new CancellationToken(true), null));

            // Save a real textured artifact for native viewer validation when requested.
            var fixture = Environment.GetEnvironmentVariable("ECHO_RESTORATION_FIXTURE");
            if (!string.IsNullOrEmpty(fixture))
            {
                using var atlas = new SKBitmap(32, 32);
                atlas.Pixels = pixels;
                using var encoded = atlas.Encode(SKEncodedImageFormat.Png, 100);
                glb.Write(fixture, mesh, texture.Uvs, encoded.ToArray());
                File.WriteAllBytes(fixture + ".source.png", bytes);
            }

            scene.Cameras[0].Centre = [100, 0, 0];
            pixels = baseline.ToArray();
            restorer.Apply(store, project, scene, mesh, texture, pixels, default, null);
            Check(pixels.SequenceEqual(baseline), "Out-of-frame projections are not clamped onto the image edge");
            scene.Cameras[0].Centre = [0, 0, 8];
            restorer.Apply(store, project, scene, mesh, texture, pixels, default, null);
            Check(pixels.SequenceEqual(baseline), "Behind-camera points remain unchanged");
            scene.Cameras[0].Centre = [0, 0, 0];
            mesh.Vertices.Add([-2, -2, 2]);
            mesh.Vertices.Add([2, -2, 2]);
            mesh.Vertices.Add([-2, 2, 2]);
            mesh.Faces.Add([3, 4, 5]);
            mesh.SourceImages.Add("");
            texture.Uvs.Add([0, 0]);
            texture.Uvs.Add([0, 0]);
            texture.Uvs.Add([0, 0]);
            restorer.Apply(store, project, scene, mesh, texture, pixels, default, null);
            Check(pixels.SequenceEqual(baseline), "Foreground geometry prevents painting the hidden surface");
            project.Settings.TextureRestoration = null;
            project.Settings.TextureCorrectLensFlare = true;
            restorer.Apply(store, project, scene, mesh, texture, pixels, default, null);
            Check(pixels.SequenceEqual(baseline), "A single photograph cannot establish a flare correction");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private void OverlapFlare()
    {
        var folder = Path.Combine(Path.GetTempPath(), "echo-flare-overlap-" + Guid.NewGuid().ToString("N"));
        var store = stores.Open(folder);
        store.Init("Flare overlap");
        try
        {
            var photos = new Dictionary<string, RestorationPhoto>();
            for (var index = 0; index < 3; index++)
            {
                using var bitmap = new SKBitmap(256, 256);
                for (var y = 0; y < 256; y++)
                {
                    for (var x = 0; x < 256; x++)
                    {
                        var original = 90 + 12 * Math.Sin(x * Math.PI / 4);
                        var value = (byte)Math.Round(index == 0 ? original * .7 + 50 : original);
                        var clippedSample = index == 0 && x == 129 && y == 129;
                        bitmap.SetPixel(x, y, clippedSample ? SKColors.White : new SKColor(value, value, value));
                    }
                }

                var id = index.ToString();
                images.Save(bitmap, store.PathFor(id + ".png"), SKEncodedImageFormat.Png);
                var photo = new Photo { Id = id, Source = id + ".png", Width = 256, Height = 256, FocalPixels = 256 };
                photos.Add(id, new RestorationPhoto(photo, new CameraPose { ImageId = id }));
            }

            var mesh = new Surface();
            for (var y = 0; y <= 32; y++)
            {
                for (var x = 0; x <= 32; x++)
                {
                    mesh.Vertices.Add([-2 + x / 8.0, -2 + y / 8.0, 4]);
                }
            }

            for (var y = 0; y < 32; y++)
            {
                for (var x = 0; x < 32; x++)
                {
                    var a = y * 33 + x;
                    mesh.Faces.Add([a, a + 1, a + 33]);
                    mesh.Faces.Add([a + 1, a + 34, a + 33]);
                    mesh.SourceImages.Add("0");
                    mesh.SourceImages.Add("0");
                }
            }

            using var rays = raycasters.Create(mesh, default);
            var fields = flareEstimator.Estimate(store, mesh, photos, rays, default);
            var referenceFields = new ReferenceLensFlareEstimator().Estimate(store, mesh, photos, rays, default);
            foreach (var id in photos.Keys)
            {
                for (var sample = 0; sample <= 128; sample++)
                {
                    var coordinate = sample / 128d;
                    Check(fields[id].At(coordinate, 1 - coordinate) == referenceFields[id].At(coordinate, 1 - coordinate),
                        "Allocation cleanup preserves the complete flare correction field");
                }
            }
            Check(fields["0"].At(.5, .5).X > 10, "Registered clean views establish a correction for the washed source");
            Check(fields["1"].At(.5, .5) == default, "Clean reference images stay unchanged");
            var project = new ProjectData
            {
                Images = photos.Values.Select(photo => photo.Photo).ToList(),
                Settings = new Settings { TextureCorrectLensFlare = true }
            };
            var scene = new ReconstructionScene { Cameras = photos.Keys.Select(id => new CameraPose { ImageId = id }).ToList() };
            var texture = new TextureResult
            {
                Size = 128,
                Uvs = mesh.Vertices.Select(point => new[] { (point[0] + 2) / 4, (point[1] + 2) / 4 }).ToList()
            };
            var pixels = Enumerable.Repeat(new SKColor(130, 130, 130), 128 * 128).ToArray();
            restorer.Apply(store, project, scene, mesh, texture, pixels, default, null);
            Check(pixels.Min(pixel => pixel.Red) < 120 && pixels.Count(pixel => pixel.Red < 125) > 100,
                "The opt-in processing pass reduces the wash across supported surface regions");
            Check(pixels[64 * 128 + 64].Red == 130, "Clipped source pixels stay unchanged even when seam correction lowered the atlas colour");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private void Flare()
    {
        var wash = LensFlareEvidence.Measure(new V3(150, 140, 130), new V3(110, 100, 90), 10, 30);
        Check(wash == new V3(40, 40, 40), "A low-contrast neutral veil provides evidence");
        Check(LensFlareEvidence.Measure(new V3(255, 250, 250), new V3(210, 210, 210), 10, 30) == default, "Clipped detail is never invented");
        Check(LensFlareEvidence.Measure(new V3(150, 140, 130), new V3(110, 100, 90), 30, 30) == default, "Brightness alone is insufficient");
        var field = new LensFlareField();
        for (var index = 0; index < 5; index++)
        {
            field.Observe(.0625, .0625, wash);
        }

        field.Solve();
        Check(field.At(.0625, .0625) == default, "Sparse observations cannot trigger correction");
        field.Observe(.0625, .0625, wash);
        field.Solve();
        Check(field.At(.0625, .0625) == new V3(32, 32, 32), "Repeated consistent evidence produces a conservative correction");
        Check(field.At(.9, .9) == default, "Unsupported regions stay unchanged");
        var painting = Painting();
        var stroke = painting.Strokes[0];
        stroke.Samples = [new TextureBrushSample { Radius = 2, Depth = .5 }];
        Check(Math.Abs(TextureRestorationBrush.Influence(stroke, new V3(1.5, 0, 0)) - .25) < 1e-10, "Brush edges feather smoothly");
        Check(TextureRestorationBrush.Influence(stroke, new V3(0, 0, 1)) == 0, "Brush depth protects other surfaces");
    }

    private TextureRestorationPainting Painting() => new()
    {
        AlignmentArtifact = "alignment-a",
        Strokes = [new TextureRestorationStroke
        {
            SourceImageId = "clean", Strength = .5,
            Samples = [new TextureBrushSample { Radius = 1, Depth = .25 }]
        }]
    };

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception(message);
        }
    }

    private void Expect<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }

        throw new Exception($"Expected {typeof(T).Name}.");
    }
}
