using Echo.Models;
using Echo.Telemetry;

namespace Echo.Mobile;

public sealed class MobileStageRunner
{
    private readonly IPerformanceTrace trace;

    public MobileStageRunner(IPerformanceTrace trace)
    {
        this.trace = trace;
    }

    public T Run<T>(string stage, Func<T> work)
    {
        using var scope = trace.Begin(stage, PerformanceSpanKind.Stage, stage: stage);
        try
        {
            return work();
        }
        catch (OperationCanceledException)
        {
            scope?.Complete(PerformanceStatus.Cancelled);
            throw;
        }
        catch
        {
            scope?.Complete(PerformanceStatus.Failed);
            throw;
        }
    }
}
