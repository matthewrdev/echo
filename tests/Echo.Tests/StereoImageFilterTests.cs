using Echo.Depth;
using Echo.Features;

namespace Echo.Tests;

public sealed class StereoImageFilterTests
{
    public StereoImageFilterTests()
    {
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Rolling stereo image filter matches independent Gaussian filtering including narrow-image borders", () =>
        {
            var random = new Random(27);
            foreach (var height in new[] { 1, 2, 7, 31 })
            {
                foreach (var width in new[] { 1, 2, 3, 6, 7, 8, 23, 64 })
                {
                    var source = Enumerable.Range(0, width * height).Select(_ => (float)random.NextDouble()).ToArray();
                    var expected = new float[source.Length];
                    GaussianBlur.Apply(source, expected, width, height, .7, default);
                    StereoImageFilter.Apply(source, width, height, default);
                    if (!source.AsSpan().SequenceEqual(expected))
                    {
                        throw new InvalidOperationException($"SIMD rolling rows changed Gaussian samples at {width}x{height}");
                    }
                }
            }
        });
    }
}
