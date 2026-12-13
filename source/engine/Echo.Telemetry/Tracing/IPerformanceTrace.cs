using Echo.Models;

namespace Echo.Telemetry;

public interface IPerformanceTrace
{
    PerformanceTraceSession BeginRun(string runId, string target, PerformanceTraceMode mode = PerformanceTraceMode.Detailed);
    PerformanceBatchRecorder? CreateBatchRecorder(string name, PerformanceBackend backend);
    PerformanceTraceScope? Begin(string name, PerformanceSpanKind kind, PerformanceBackend backend = PerformanceBackend.Cpu, string? stage = null);
    void Operation(OperationProgress progress, PerformanceBackend? backend = null);
    void PhotoLinking(PhotoLinkingTrace linking);
    void EndOperation();
    void Measurement(string name, double value, string unit = "items");
}
