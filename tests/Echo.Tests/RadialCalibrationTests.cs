using Echo.Models;
using Echo.Optimization;
using Echo.Pipeline.Alignment;
using SkiaSharp;

namespace Echo.Tests;

public sealed class RadialCalibrationTests
{
    private readonly IBundleAdjuster adjuster;

    public RadialCalibrationTests(IBundleAdjuster adjuster)
    {
        this.adjuster = adjuster;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Radial fit recovers a shared lens from multi-view tracks", RecoverLens);
        tests.Run("Rectified image samples and sparse pixels agree", CheckRectification);
        tests.Run("Calibration rejects folds and incompatible camera groups", CheckGuards);
    }

    private void RecoverLens()
    {
        var project = new ProjectData();
        project.Settings.BundleIterations = 50;
        var scene = new ReconstructionScene();
        var pairs = new List<ImagePair>();
        var lens = new RadialLens(.06, -.04);
        var random = new Random(123);
        for (var camera = 0; camera < 8; camera++)
        {
            var id = $"camera{camera}";
            project.Images.Add(new Photo { Id = id, Width = 1200, Height = 900, FocalPixels = 800, Camera = "fixture" });
            scene.Cameras.Add(new CameraPose
            {
                ImageId = id,
                Centre = [(camera % 4 - 1.5) * 1.5, camera / 4 * 2 - 1, .5 * Math.Sin(camera)],
                FocalPixels = camera % 2 == 0 ? 798 : 800
            });
            if (camera > 0)
            {
                pairs.Add(new ImagePair { A = scene.Cameras[camera - 1].ImageId, B = id });
            }
        }

        for (var index = 0; index < 300; index++)
        {
            var x = random.NextDouble() * 8 - 4;
            var y = random.NextDouble() * 6 - 3;
            var z = 10 + random.NextDouble() * 6;
            var pixels = scene.Cameras.Select(camera =>
            {
                var u = (x - camera.Centre[0]) / (z - camera.Centre[2]);
                var v = (y - camera.Centre[1]) / (z - camera.Centre[2]);
                var scale = 800 * lens.Scale(u * u + v * v);
                return new[] { 600 + scale * u, 450 + scale * v };
            }).ToArray();
            for (var i = 0; i < pairs.Count; i++)
            {
                pairs[i].Matches.Add(new Match { A = pixels[i], B = pixels[i + 1], Manual = true });
            }
        }

        var fit = adjuster.RefineRadial(project, scene, pairs, default);
        Check(Math.Abs(fit.K1 - lens.K1) < .005 && Math.Abs(fit.K2 - lens.K2) < .01, $"Unexpected lens {fit}");
        Check(scene.Cameras.Select(camera => camera.FocalPixels).Distinct().Count() == 1, "Focal lengths diverged");
        Check(scene.Bundle!.FinalMedianError < .02, "Large residual after joint fit");
    }

    private void CheckRectification()
    {
        var calibration = new LensCalibration
        {
            Lens = new RadialLens(.07, -.05),
            Width = 200,
            Height = 160,
            FocalPixels = 140,
            RectifiedFocalPixels = 144
        };
        using var input = new SKBitmap(200, 160);
        for (var y = 0; y < 160; y++)
        {
            for (var x = 0; x < 200; x++)
            {
                input.SetPixel(x, y, new SKColor((byte)x, (byte)y, 0));
            }
        }

        using var result = RadialImageMapping.Remap(input, calibration, default);
        var mapping = RadialImageMapping.Prepare(calibration, default);
        using var mapped = RadialImageMapping.Remap(input, calibration, default, mapping);
        Check(result.GetPixelSpan().SequenceEqual(mapped.GetPixelSpan()), "Shared mapping changed interpolation or rounding");
        foreach (var x in new[] { 0, 45, 100, 170, 199 })
        {
            var pixel = result.GetPixel(x, 12);
            var rectified = calibration.Rectify([pixel.Red + .5, pixel.Green + .5]);
            Check(Math.Abs(rectified[0] - x - .5) < .6 && Math.Abs(rectified[1] - 12.5) < .6, "Pixel and ray disagree");
        }
    }

    private void CheckGuards()
    {
        Check(!new RadialLens(-.4, 0).IsPlausible(1), "Accepted a folded radius");
        Check(!new RadialLens(double.NaN, 0).IsPlausible(1), "Accepted a non-finite lens");
        var scene = new ReconstructionScene { Bundle = new BundleReport { Tracks = 2000, FinalMedianError = .5 } };
        var project = new ProjectData();
        for (var i = 0; i < 12; i++)
        {
            var id = $"photo{i}";
            project.Images.Add(new Photo { Id = id, Width = 4000, Height = 3000, FocalPixels = 2700, Camera = "fixture" });
            scene.Cameras.Add(new CameraPose { ImageId = id, FocalPixels = 2800 });
        }

        Check(RadialCalibrationPolicy.CanFit(project, scene), "Rejected a homogeneous group");
        project.Images[0].FocalPixels = 3100;
        Check(!RadialCalibrationPolicy.CanFit(project, scene), "Mixed lenses shared a calibration");
    }

    private void Check(bool valid, string message)
    {
        if (!valid)
        {
            throw new InvalidOperationException(message);
        }
    }
}
