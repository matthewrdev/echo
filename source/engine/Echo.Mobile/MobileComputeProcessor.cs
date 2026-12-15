using Echo.Compute;
using Echo.Models;
using Echo.Telemetry;

namespace Echo.Mobile;

public sealed class MobileComputeProcessor : IMobileProcessor, IDisposable
{
    private readonly IMobileProcessor processor;
    private readonly IComputeService compute;
    private readonly IPerformanceTrace trace;
    private readonly IMobilePerformanceTraceWriter traces;
    private readonly IDisposable[] resources;
    private readonly Echo.Resources.IProcessingResourcePlanner planner;
    private readonly IWorkPacing pacing;

    public MobileComputeProcessor(IMobileProcessor processor, IComputeService compute, IPerformanceTrace trace,
        IMobilePerformanceTraceWriter traces, Echo.Resources.IProcessingResourcePlanner planner, IWorkPacing pacing, params IDisposable[] resources)
    {
        this.planner = planner;
        this.pacing = pacing;
        this.processor = processor;
        this.compute = compute;
        this.trace = trace;
        this.traces = traces;
        this.resources = resources;
    }

    public MobilePreview Process(MobileAlignmentRequest request, Action<MobileJobStatus> progress, CancellationToken cancellation)
    {
        using var timing = trace.BeginRun(request.CaptureId, request.Target);
        var settings = request.Settings ?? throw new EchoException("Processing settings are required.", 2);
        var plan = planner.PlanMobile(settings.FusionMemoryBudgetMb);
        using var stage = planner.BeginStage(plan, request.Target, trace.Measurement, pacing, MobileProcessingPolicy.MaximumWorkers);
        using var scope = compute.BeginScope(stage.AcceleratorBytes);
        progress(new MobileJobStatus("running", "Metal GPU enabled where available; CPU fallback is reported", Stage: "features"));
        var preview = processor.Process(request, update =>
        {
            if (update.Operation != null)
            {
                trace.Operation(update.Operation);
            }

            progress(update);
        }, cancellation);
        timing.Finish(PerformanceStatus.Completed);
        var document = timing.Snapshot();
        document.Summary.RunId = preview.RunId;
        traces.Write(request.InputDirectory, document);
        if (preview.Quality != null)
        {
            Echo.Projects.QualityTraceStatistics.Apply(preview.Quality, document);
        }
        preview.GpuOperations = scope.Executions.Select(execution => execution.Operation.ToString()).Distinct().Order().ToList();
        preview.GpuDevices = scope.Devices.ToList();
        foreach (var execution in preview.DepthExecutions.Where(execution => execution.AcceleratedSearches > 0))
        {
            if (!preview.GpuOperations.Contains("Depth"))
            {
                preview.GpuOperations.Add("Depth");
            }

            if (execution.Device != null && !preview.GpuDevices.Contains(execution.Device))
            {
                preview.GpuDevices.Add(execution.Device);
            }
        }

        preview.GpuMilliseconds = document.Statistics.Sum(statistic => statistic.GpuMilliseconds ?? 0);
        if (preview.GpuOperations.Count == 0)
        {
            preview.Warnings.Add("No Metal work was executed. This run used the CPU.");
        }

        return preview;
    }

    public void Dispose()
    {
        foreach (var resource in resources)
        {
            resource.Dispose();
        }
    }
}
