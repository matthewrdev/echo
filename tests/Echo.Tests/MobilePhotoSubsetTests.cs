using Echo.Mobile;
using Echo.Models;
using SkiaSharp;

namespace Echo.Tests;

public sealed class MobilePhotoSubsetTests
{
    private readonly MobileEngineComposition composition;

    public MobilePhotoSubsetTests(MobileEngineComposition composition)
    {
        this.composition = composition;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Mobile likeness preview trims duplicates without modifying source photos", Preview);
    }

    private void Preview()
    {
        var directory = Path.Combine(Path.GetTempPath(), "echo-subset-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var paths = Enumerable.Range(0, 3).Select(index => Path.Combine(directory, index + ".jpg")).ToList();
            using var bitmap = new SKBitmap(64, 64);
            for (var y = 0; y < 64; y++)
            {
                for (var x = 0; x < 64; x++)
                {
                    bitmap.SetPixel(x, y, (x / 8 + y / 8) % 2 == 0 ? SKColors.Black : SKColors.White);
                }
            }
            using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 95);
            var original = encoded.ToArray();
            foreach (var path in paths)
            {
                File.WriteAllBytes(path, original);
            }
            var planner = composition.CreatePhotoSubsetPlanner();
            var request = new MobilePhotoSubsetRequest { Paths = paths };
            var result = planner.Plan(request, default);
            if (result.KeptPaths.Count != 1 || result.AlgorithmVersion != "photo-trimming-v2")
            {
                throw new InvalidOperationException("Mobile preview must use the desktop duplicate algorithm.");
            }
            if (paths.Any(path => !File.ReadAllBytes(path).SequenceEqual(original)))
            {
                throw new InvalidOperationException("Preview modified an original.");
            }
            try
            {
                planner.Plan(request, new CancellationToken(true));
                throw new InvalidOperationException("Preview ignored cancellation.");
            }
            catch (OperationCanceledException)
            {
            }
            try
            {
                planner.Plan(new MobilePhotoSubsetRequest { Paths = [paths[0], paths[0]] }, default);
                throw new InvalidOperationException("Preview accepted repeated paths.");
            }
            catch (EchoException)
            {
            }
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
