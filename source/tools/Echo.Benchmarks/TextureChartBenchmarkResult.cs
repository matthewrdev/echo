using Echo.Texturing.Charts;

namespace Echo.Benchmarks;

public sealed record TextureChartBenchmarkResult(string Mode, int MaximumFaces, int PackingSize,
    double ChartSeconds, double PackingSeconds, TextureChartReport Charts, TextureChartAuditResult Audit);
