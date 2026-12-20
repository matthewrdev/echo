using Echo.Depth;
using Echo.Geometry;

namespace Echo.Tests;

public sealed class DepthSupportTests
{
    private readonly IDepthCostAccelerator[] accelerators;

    public DepthSupportTests(IEnumerable<IDepthCostAccelerator> accelerators)
    {
        this.accelerators = accelerators.ToArray();
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Support windows include sub-plane shifts and fall back across discontinuities", VerifyBounds);
        tests.Run("Stereo screening retains competing minima outside the support window", VerifySearch);
    }

    private void VerifyBounds()
    {
        const int width = 7;
        const int pixel = 10;
        var depth = new float[width * 3];
        var planes = Enumerable.Range(0, 96).Select(i => 1 / (.5 - i / 256d)).ToArray();
        Check(Window() == null, "No unfiltered support");
        for (var i = 0; i < planes.Length; i++)
        {
            // An anchor two columns out can support the adjacent median.
            var anchor = (float)planes[i];
            depth[pixel - width + 2] = anchor;
            var start = Window();
            if (!start.HasValue)
            {
                continue;
            }

            Check(start % 2 == 0, "CPU SIMD lanes must stay paired");
            for (var j = 0; j < planes.Length; j++)
            {
                var near = 1 / (.5 - (j - .5) / 256);
                var far = 1 / (.5 - (j + .5) / 256);
                if (far >= anchor * .95 / 1.05 && near <= anchor * 1.05 / .95)
                {
                    Check(j >= start && j < start + DepthSearchSample.SupportWindowSize, "Excluded a possible contributor");
                }
            }
        }

        Check(Window() == 64, "The far end of the grid should be covered");
        depth[pixel + width - 2] = (float)planes[0];
        Check(Window() == null, "Conflicting near and far support needs the whole grid");
        depth[pixel - width + 2] = 0;
        Check(Window() == 0, "The near end of the grid should be covered");
        Check(DepthSampleFilter.SupportWindowStart(depth, width, pixel, planes.AsSpan(0, 65)) == null,
            "Unaligned grids must use the ordinary search");

        int? Window() => DepthSampleFilter.SupportWindowStart(depth, width, pixel, planes);
    }

    private void VerifySearch()
    {
        var random = new Random(831);
        var gray = Enumerable.Range(0, 64 * 64).Select(_ => random.NextSingle()).ToArray();
        var view = new StereoView
        {
            Centre = new V3(1, 0, 0),
            WorldToCamera = [1, 0, 0, 0, 1, 0, 0, 0, 1],
            Width = 64,
            Height = 64,
            Focal = 32,
            Gray = gray,
            PatchRight = new V3(1d / 32, 0, 0),
            PatchDown = new V3(0, 1d / 32, 0)
        };
        // Plane i projects to x = 16 + i / 8. Start with a unique
        // match at plane 80, then duplicate it at the distant plane 16.
        var patch = new double[25];
        var norm = StereoDepthSearch.NormalizePatch(gray, 64, 26, 32, patch);
        var sample = new DepthSearchSample
        {
            Ray = new V3(0, 0, 1),
            Norm = norm,
            Patch = patch,
            Hypotheses = Enumerable.Range(0, 96).Select(i => 1 / (.5 - i / 256d)).ToArray()
        };
        var costs = new double[96];
        Array.Fill(costs, double.NaN);
        Check(!Search(0, out _) && double.IsNaN(costs[80]), "A miss must leave the rest of the grid unscored");
        Check(Search(null, out var expected), "The full grid must contain a unique match");
        Check(Search(54, out var actual) && actual == expected, "A hit must preserve the full-grid interpolated depth");
        for (var row = 30; row <= 34; row++)
        {
            Array.Copy(gray, row * 64 + 24, gray, row * 64 + 16, 5);
        }

        Check(!Search(null, out _) && !Search(54, out _), "The other minimum must still veto this match");
        if (Environment.GetEnvironmentVariable("ECHO_TEST_METAL") == "1")
        {
            VerifyMetal(view, sample);
            VerifyMetal(view, sample with
            {
                Hypotheses = Enumerable.Range(0, 128).Select(i => 1 / (.5 - i / 256d)).ToArray()
            });
        }

        bool Search(int? start, out double selected) => StereoDepthSearch.SearchDepth([view], default, sample.Ray,
            patch, norm, sample.Hypotheses.Span, costs, true, default, out selected, out _, start);
    }

    private void VerifyMetal(StereoView view, DepthSearchSample sample)
    {
        using var session = accelerators.Single(item => item.Backend == "metal").Open([view], default);
        int?[] starts = [null, 0, 32, 54, 64];
        var samples = Enumerable.Range(0, 259).Select(i => sample with
        {
            SupportWindowStart = starts[i % starts.Length]
        }).ToArray();
        var planes = sample.Hypotheses.Length;
        var costs = new float[samples.Length * planes];
        var reference = new float[costs.Length];
        session.Calculate(default, samples, reference, default);
        var expected = reference.AsSpan(0, planes).ToArray().Min();
        Check(expected < DepthSearchSample.AcceptanceThreshold, "The full GPU search must contain a match");
        var small = session.CalculateGlobal(default, samples[..3], costs, default, out var compact);
        Check(!compact && costs.AsSpan(0, small).SequenceEqual(reference.AsSpan(0, 3 * planes)),
            "Small batches must still return complete rows");
        var count = session.CalculateGlobal(default, samples, costs, default, out var summarized);
        var stride = summarized ? DepthCostSummary.Stride(planes) : planes;
        Check(count == samples.Length * stride, "Truncated screened batch");
        for (var i = 0; i < samples.Length; i++)
        {
            var row = costs.AsSpan(i * stride, stride);
            if (samples[i].SupportWindowStart == 32)
            {
                var best = summarized ? row[2] : row.ToArray().Min();
                Check(best >= DepthSearchSample.AcceptanceThreshold, "A window between the two matches must reject");
                continue;
            }

            var full = reference.AsSpan(i * planes, planes);
            if (summarized)
            {
                Check(row[2] == expected && BitConverter.SingleToInt32Bits(row[0]) == full.IndexOf(expected),
                    "Window changed the best score or first winner");
                Check(!StereoDepthSearch.SelectSummary([view], default, sample.Ray, sample.Hypotheses.Span, row, out _, out _),
                    "A competitor outside the window was lost");
            }
            else
            {
                Check(row.SequenceEqual(full), "A window hit must preserve every cost on matrix fallback");
            }
        }
    }
}
