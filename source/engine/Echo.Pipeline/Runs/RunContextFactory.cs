using Echo.Resources;
using Echo.Compute;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Artifacts;
using Echo.Projects;
using Echo.Storage.Artifacts;
using Echo.Storage.Resources;
using Echo.Storage;
using Echo.Telemetry;

namespace Echo.Pipeline.Runs;

public sealed class RunContextFactory : IRunContextFactory
{
    private readonly ICheckpointStore checkpointStore;
    private readonly IJsonCodec jsonCodec;
    private readonly IFileOperations fileOperations;
    private readonly IBulkArtifactStore bulk;
    private readonly IProcessingResourcePlanner resources;
    private readonly IProcessTelemetryReader telemetry;
    private readonly IPowerTelemetryReader power;
    private readonly IComputeService? compute;
    private readonly IPerformanceTrace trace;
    private readonly IPerformanceTraceStore traces;

    public RunContextFactory(ICheckpointStore checkpointStore, IJsonCodec jsonCodec, IFileOperations fileOperations,
        IBulkArtifactStore bulk, IProcessingResourcePlanner resources, IProcessTelemetryReader telemetry, IPowerTelemetryReader power, IPerformanceTrace trace, IPerformanceTraceStore traces, IComputeService? compute = null)
    {
        this.checkpointStore = checkpointStore;
        this.jsonCodec = jsonCodec;
        this.fileOperations = fileOperations;
        this.bulk = bulk;
        this.resources = resources;
        this.telemetry = telemetry;
        this.power = power;
        this.compute = compute;
        this.trace = trace;
        this.traces = traces;
    }

    public RunContext Create(IProjectStore store, RunData run, CancellationToken cancellation, Action<object>? output, bool headless = false, RunOutputMode? outputMode = null, PerformanceTraceMode traceMode = PerformanceTraceMode.Summary)
    {
        return new RunContext(store, run, cancellation, output, checkpointStore, jsonCodec, fileOperations, bulk, resources,
            resources.Plan(store.Load().Settings), resources.CreateTracker(), new ProcessingTelemetryTracker(telemetry, power), trace, traces, compute, headless, outputMode, traceMode);
    }
}
