using Echo.Geometry;
using Echo.Models;

namespace Echo.Depth;

// A read-only geometry view keeps paged stereo checkpoints reusable across runs.
internal sealed class SubjectDepthSamples : IDepthSamples
{
    private readonly DepthMap source;
    private readonly SubjectCoverage coverage;
    private readonly DepthView view;

    public SubjectDepthSamples(DepthMap source, SubjectCoverage coverage)
    {
        this.source = source;
        this.coverage = coverage;
        view = coverage.View(source);
    }

    public int Count => source.SampleCount;

    public float DepthAt(int index)
    {
        var depth = source.DepthAt(index);
        return Outside(index, depth) ? 0 : depth;
    }

    public void ReadDepth(int start, Span<float> destination)
    {
        source.ReadDepth(start, destination);
        for (var index = 0; index < destination.Length; index++)
        {
            if (Outside(start + index, destination[index]))
            {
                destination[index] = 0;
            }
        }
    }

    public float ConfidenceAt(int index) => Outside(index, source.DepthAt(index)) ? 0 : source.ConfidenceAt(index);

    public void ReadConfidence(int start, Span<float> destination)
    {
        source.ReadConfidence(start, destination);
        Span<float> depths = stackalloc float[1024];
        for (var offset = 0; offset < destination.Length; offset += depths.Length)
        {
            var block = depths[..Math.Min(depths.Length, destination.Length - offset)];
            source.ReadDepth(start + offset, block);
            for (var index = 0; index < block.Length; index++)
            {
                if (Outside(start + offset + index, block[index]))
                {
                    destination[offset + index] = 0;
                }
            }
        }
    }

    private bool Outside(int index, float depth) => depth > coverage.Limit
        && !coverage.NeedsWideViews(view.Point(index % source.Width, index / source.Width, depth));
}
