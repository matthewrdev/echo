using Echo.Models;

namespace Echo.Telemetry;

public sealed class PerformanceTraceService : IPerformanceTrace
{
    private readonly AsyncLocal<PerformanceTraceSession?> session = new();
    private readonly AsyncLocal<PerformanceTraceScope?> scope = new();
    private readonly bool captureProcessMetrics;

    public PerformanceTraceService(bool captureProcessMetrics = true)
    {
        this.captureProcessMetrics = captureProcessMetrics;
    }

    public PerformanceTraceSession BeginRun(string runId, string target, PerformanceTraceMode mode = PerformanceTraceMode.Detailed)
    {
        var previous = session.Value;
        var previousScope = scope.Value;
        var current = new PerformanceTraceSession(runId, target, () =>
        {
            session.Value = previous;
            scope.Value = previousScope;
        }, captureProcessMetrics: captureProcessMetrics, mode: mode);
        session.Value = current;
        scope.Value = null;
        return current;
    }

    public PerformanceTraceScope? Begin(string name, PerformanceSpanKind kind, PerformanceBackend backend = PerformanceBackend.Cpu, string? stage = null)
    {
        var current = session.Value;
        if (current == null)
        {
            return null;
        }

        var previous = scope.Value;
        var parent = previous?.EffectiveParent;
        var result = current.Begin(name, kind, backend, stage ?? parent?.Span.Stage ?? "preparation", parent,
            () => scope.Value = previous);
        scope.Value = result;
        return result;
    }

    public PerformanceBatchRecorder? CreateBatchRecorder(string name, PerformanceBackend backend)
    {
        var current = session.Value;
        if (current == null || current.Mode != PerformanceTraceMode.Summary)
        {
            return null;
        }

        var stage = scope.Value?.Span.Stage ?? "preparation";
        return new PerformanceBatchRecorder(current, new PerformanceStatisticKey(stage, name, PerformanceSpanKind.Compute, backend));
    }

    public void Operation(OperationProgress progress, PerformanceBackend? backend = null) => scope.Value?.Operation(progress, backend);

    public void PhotoLinking(PhotoLinkingTrace linking) => session.Value?.RecordPhotoLinking(linking);

    public void EndOperation() => scope.Value?.EndOperation();

    public void Measurement(string name, double value, string unit = "items")
        => session.Value?.Measurement(scope.Value?.Span.Stage ?? "preparation", name, value, unit);
}
