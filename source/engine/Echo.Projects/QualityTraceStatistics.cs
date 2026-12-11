using Echo.Models;

namespace Echo.Projects;

public static class QualityTraceStatistics
{
    public static void Apply(QualityStatistics quality, PerformanceTraceDocument trace)
    {
        quality.ProcessingSeconds = trace.Summary.DurationMilliseconds / 1000;
        quality.StageSeconds = trace.Spans.Where(span => span.Kind == PerformanceSpanKind.Stage)
            .GroupBy(span => span.Stage).ToDictionary(group => group.Key, group => group.Sum(span => span.DurationMilliseconds) / 1000);
    }
}
