using Echo.Models;
using Echo.Depth;

namespace Echo.Tests;

public sealed class DepthSkyFilterTests
{
    public DepthSkyFilterTests()
    {
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Sky search masks protect every surviving pixel's full raw-depth neighbourhood", () =>
        {
            var semantics = new SemanticMap
            {
                ImageId = "guard",
                Width = 4,
                Height = 4,
                Sky = [255, 255, 255, 255, 255, 255, 255, 255, 255, 100, 255, 255, 0, 0, 255, 255]
            };
            foreach (var width in new[] { 1, 2, 3, 17, 32 })
            {
                const int height = 19;
                var mask = DepthSkyFilter.CreateSearchMask(semantics, "guard", width, height, default);
                var map = new DepthMap
                {
                    ImageId = "guard",
                    Width = width,
                    Height = height,
                    Depth = Enumerable.Repeat(10f, width * height).ToArray(),
                    Confidence = Enumerable.Repeat(.9f, width * height).ToArray()
                };
                DepthSkyFilter.Apply(map, semantics, default, out var retained);
                Check(retained == map.Depth.Count(value => value > 0 && float.IsFinite(value)), "Incorrect retained depth count");
                Check(mask.Any(skip => skip), "The interior still permits useful work reduction");
                for (var y = 0; y < height; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        var allSky = true;
                        for (var dy = -1; dy <= 1; dy++)
                        {
                            for (var dx = -1; dx <= 1; dx++)
                            {
                                var sample = Math.Clamp(y + dy, 0, height - 1) * width + Math.Clamp(x + dx, 0, width - 1);
                                allSky &= map.Depth[sample] == 0;
                            }
                        }

                        Check(mask[y * width + x] == allSky, "The separable filter changed the sky guard");
                    }
                }
            }
        });
        tests.Run("Sky depth filtering removes confident clouds, preserves uncertain silhouettes and clears confidence", () =>
        {
            var semantics = new SemanticMap
            {
                ImageId = "sky",
                Width = 4,
                Height = 4,
                Sky = [255, 255, 255, 255, 255, 255, 255, 255, 100, 100, 0, 0, 0, 0, 0, 0]
            };
            var map = new DepthMap
            {
                ImageId = "sky",
                Width = 16,
                Height = 16,
                Depth = Enumerable.Repeat(10f, 256).ToArray(),
                Confidence = Enumerable.Repeat(.9f, 256).ToArray()
            };
            var removed = DepthSkyFilter.Apply(map, semantics, default);
            Check(removed > 0 && removed < 128, "Only the confidently classified sky interior should be removed");
            Check(map.Depth[0] == 0 && map.Confidence[0] == 0, "The image border must not leave a strip of sky depth");
            Check(map.Depth[8 * 16 + 8] == 10 && map.Confidence[8 * 16 + 8] == .9f, "Uncertain skyline geometry must remain unchanged");
            Check(map.Depth[255] == 10, "Foreground remains unchanged");
            Check(DepthSkyFilter.Apply(map, semantics, default) == 0, "Filtering is idempotent");
        });
        tests.Run("Sky filtering refuses missing or mismatched evidence instead of claiming success", () =>
        {
            var map = new DepthMap { ImageId = "image", Width = 1, Height = 1, Depth = [12], Confidence = [.9f] };
            foreach (var semantics in new[]
            {
                new SemanticMap { ImageId = "image", Width = 1, Height = 1 },
                new SemanticMap { ImageId = "different", Width = 1, Height = 1, Sky = [255] }
            })
            {
                try
                {
                    DepthSkyFilter.Apply(map, semantics, default);
                    throw new InvalidOperationException("Invalid evidence was accepted");
                }
                catch (ArgumentException)
                {
                    Check(map.Depth[0] == 12, "Invalid evidence must not erase geometry");
                }
            }
        });
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
