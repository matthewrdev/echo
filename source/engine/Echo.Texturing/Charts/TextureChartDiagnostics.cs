using Echo.Texturing.Layout;

namespace Echo.Texturing.Charts;

internal sealed class TextureChartDiagnostics
{
    private readonly Dictionary<string, TextureChartAttempt> attempts = [];

    public long TopologyRejectedCandidates
    {
        get; set;
    }
    public int FaceLimitedRegions
    {
        get; set;
    }
    public int RecursiveSplits
    {
        get; set;
    }
    public int InitialRegions
    {
        get; set;
    }

    public void Record(string phase, string method, TextureChartFailure failure, int triangles)
    {
        var key = $"{phase}/{method}/{failure}";
        var previous = attempts.GetValueOrDefault(key) ?? new TextureChartAttempt(phase, method, failure, 0, 0);
        attempts[key] = previous with
        {
            Attempts = previous.Attempts + 1,
            TriangleVisits = previous.TriangleVisits + triangles
        };
    }

    public TextureChartReport Finish(TextureChartGeometry geometry, IReadOnlyList<TexturePatch> patches,
        IReadOnlyList<bool>? inferred, IReadOnlyList<int>? groups, CancellationToken cancellation)
    {
        var sourceEdges = 0L;
        var hardEdges = 0L;
        for (var face = 0; face < geometry.Surface.Faces.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var edge = 0; edge < 3; edge++)
            {
                var adjacent = geometry.Neighbours[face * 3 + edge];
                if (adjacent <= face)
                {
                    continue;
                }

                if (inferred != null && inferred[face] != inferred[adjacent])
                {
                    sourceEdges++;
                }

                if (groups != null && groups[face] != groups[adjacent])
                {
                    hardEdges++;
                }
            }
        }

        return new TextureChartReport
        {
            Faces = geometry.Surface.Faces.Count,
            InitialRegions = InitialRegions,
            FinalCharts = patches.Count,
            TinyCharts = patches.Count(patch => patch.Faces.Count <= 4),
            LargestChart = patches.Count == 0 ? 0 : patches.Max(patch => patch.Faces.Count),
            SourceBoundaryEdges = sourceEdges,
            HardBoundaryEdges = hardEdges,
            TopologyRejectedCandidates = TopologyRejectedCandidates,
            FaceLimitedRegions = FaceLimitedRegions,
            RecursiveSplits = RecursiveSplits,
            Attempts = attempts.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => entry.Value).ToArray()
        };
    }
}
