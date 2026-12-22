using Echo.Pipeline.Filtering;
using Echo.Pipeline.Semantics;
using Echo.Resources;
using System.Diagnostics;
using Echo.Compute;
using Echo.Depth;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Artifacts;
using Echo.Projects;
using Echo.Storage.Artifacts;
using Echo.Storage.Resources;
using Echo.Storage;
using Echo.Telemetry;

namespace Echo.Pipeline.Runs;

public sealed class RunContext : IDisposable
{
    internal Echo.Geometry.GuidedSeedCache GuidedSeeds { get; } = new();

    private readonly ICheckpointStore checkpoints;
    private readonly IJsonCodec jsonCodec;
    private readonly RunProgressJournal journal;
    private readonly object reportGate = new();
    private readonly OperationProgressFilter progressFilter = new();
    private readonly Stopwatch progressClock = Stopwatch.StartNew();
    private readonly RunArtifactPublisher publisher;
    private readonly RunResourceSession resources;
    private readonly IBulkArtifactStore bulk;
    private readonly IProcessingResourcePlanner resourcePlanner;
    private long lastResourceReport;
    private long lastPreviewControlCheck = long.MinValue;
    private RunOutputMode projectOutputMode = RunOutputMode.Full;
    private readonly RunOutputMode? outputMode;
    private readonly PerformanceTraceMode traceMode;
    private readonly ProcessingTelemetryTracker telemetry;
    private readonly IComputeService? compute;
    private readonly RunTraceRecorder recorder;

    public IPerformanceTrace Trace
    {
        get;
    }

    public RunContext(IProjectStore store,
        RunData run,
        CancellationToken cancellation,
        Action<object>? output,
        ICheckpointStore checkpoints,
        IJsonCodec jsonCodec,
        IFileOperations fileOperations, IBulkArtifactStore bulk, IProcessingResourcePlanner resourcePlanner, ProcessingResourcePlan resources, ProcessingMemoryTracker memory,
        ProcessingTelemetryTracker telemetry, IPerformanceTrace trace, IPerformanceTraceStore traces, IComputeService? compute = null, bool headless = false, RunOutputMode? outputMode = null, PerformanceTraceMode traceMode = PerformanceTraceMode.Summary)
    {
        this.compute = compute;
        Headless = headless;
        this.outputMode = outputMode;
        this.traceMode = traceMode;
        Trace = trace;
        Store = store;
        Run = run;
        Cancellation = cancellation;
        this.checkpoints = checkpoints;
        this.jsonCodec = jsonCodec;
        this.bulk = bulk;
        this.resourcePlanner = resourcePlanner;
        this.resources = new RunResourceSession(store, run.Id, bulk, resourcePlanner, resources, memory, telemetry);
        Memory = memory;
        this.telemetry = telemetry;
        ProcessingProject = run.Snapshot;
        Images = run.Snapshot.Images
            .Where(image => image.Enabled)
            .OrderBy(image => image.CapturedAt)
            .ThenBy(image => image.Name)
            .ToList();
        if (run.ProcessingMetadataFile != null && run.ProcessingMetadataFile != RunProcessingJournal.FileName)
        {
            throw new EchoException($"Run {run.Id} has unsupported processing metadata.", 2);
        }

        var directory = store.PathFor($"runs/{run.Id}");
        recorder = new RunTraceRecorder(traces, directory, Report);
        journal = new RunProgressJournal(directory, run, fileOperations, output, this.resources.Measure);
        publisher = new RunArtifactPublisher(store, run, journal, reportGate, trace, () => OutputMode);
    }

    public bool LivePreviewsEnabled => OutputMode == RunOutputMode.Full;

    public RunOutputMode OutputMode
    {
        get
        {
            if (outputMode.HasValue)
            {
                return Headless && outputMode == RunOutputMode.Full ? RunOutputMode.Stages : outputMode.Value;
            }

            var now = Environment.TickCount64;
            if (lastPreviewControlCheck == long.MinValue || now - lastPreviewControlCheck >= 250)
            {
                var path = Store.PathFor("work/output-mode");
                var mode = File.Exists(path) ? File.ReadAllText(path).Trim() : "";
                projectOutputMode = mode switch
                {
                    "final" => RunOutputMode.Final,
                    "stages" => RunOutputMode.Stages,
                    _ => RunOutputMode.Full
                };
                lastPreviewControlCheck = now;
            }

            return Headless && projectOutputMode == RunOutputMode.Full ? RunOutputMode.Stages : projectOutputMode;
        }
    }

    public string ComputeImplementation(ComputeOperation operation) =>
        Run.Snapshot.Settings.ComputeBackend == ComputeBackend.Cpu ? "cpu" : compute?.GetImplementation(operation) ?? "cpu";

    public IProjectStore Store
    {
        get;
    }

    public ProcessingMemoryTracker Memory
    {
        get;
    }

    public ProcessingResourcePlan Resources => resources.Plan;
    public long WorkingMemoryBytes => Resources.WorkingBytes;
    public ResourceSession? Allocation => resourcePlanner.Current;
    public long ComputeBudgetBytes => Allocation?.AcceleratorBytes
        ?? ResourceSizing.AcceleratorBudget(resourcePlanner.Hardware, WorkingMemoryBytes, Run.Target);

    public ResourceSession BeginResources(string stage)
    {
        return resourcePlanner.BeginStage(Resources, stage, Trace.Measurement);
    }

    public bool Paged => resources.Paged;
    public BulkDataSession Data => resources.Data;
    public WorkBuffers? Work => resources.Work;
    public string ScratchDirectory => resources.ScratchDirectory;

    internal SemanticSessionPreparation SemanticPreparation { get; } = new();

    public void Dispose()
    {
        SemanticPreparation.Dispose();
        lock (reportGate)
        {
            ReleaseStageResources();
            Memory.Dispose();
            recorder.Dispose();
            journal.Dispose();
            publisher.Dispose();
        }
    }

    public void ReleaseStageResources()
    {
        lock (reportGate)
        {
            resources.Release();
        }
    }

    public void PrepareStageResources(string stage)
    {
        lock (reportGate)
        {
            resources.Prepare(stage);
        }
    }

    public T ReadData<T>(string path)
    {
        Cancellation.ThrowIfCancellationRequested();
        return Paged && bulk.SupportsPaging(typeof(T)) ? Data.Read<T>(path) : jsonCodec.Read<T>(path);
    }

    public IEnumerable<VolumeSample> ReadArtifactChunk(string artifact)
        => jsonCodec.Read<FusedVolume>(Store.PathFor(artifact + "/volume.json")).Samples;


    public void ReportResources()
    {
        lock (reportGate)
        {
            journal.FlushEventHistory(force: false);
            var usage = resources.Measure();
            if (usage.WorkingSetBytes > Resources.MemoryBytes)
            {
                throw new EchoException($"Processing exceeded its {Resources.MemoryBytes / 1048576:N0} MiB RAM budget (observed {usage.WorkingSetBytes / 1048576:N0} MiB, including registered native workers). Completed checkpoints are retained. Increase ProcessingMemoryBudgetMb and resume; resolution was not changed.", 5);
            }

            if (Run.Progress != null && Environment.TickCount64 - lastResourceReport >= 5000)
            {
                lastResourceReport = Environment.TickCount64;
                var priority = telemetry.HighestThreadPriority;
                if (priority.HasValue)
                {
                    recorder.Session?.RecordPriority(Run.Progress.Stage, priority.Value);
                }

                var power = telemetry.ReadPower();
                if (power != null)
                {
                    recorder.Session?.RecordPower(Run.Progress.Stage, power);
                }

                Run.Progress.Resources = usage;
                journal.SaveProgress(true);
                Report("resourceProgress", new Dictionary<string, object?>
                {
                    ["stage"] = Run.Progress.Stage,
                    ["highestThreadPriority"] = priority,
                    ["power"] = power == null ? null : PowerEventValues.Encode(power),
                    ["resources"] = RunEventValues.Resources(usage)
                });
            }
            else
            {
                return;
            }
        }

        // Trace checkpoints have their own writer lock. Let image and pair
        // workers publish while the trace journal is persisted.
        SaveTrace();
    }

    public bool Headless
    {
        get;
    }

    public RunData Run
    {
        get;
    }
    public CancellationToken Cancellation
    {
        get;
    }
    public IReadOnlyList<Photo> Images
    {
        get; private set;
    }

    internal IReadOnlyList<TerrainFootprint> TerrainFootprints { get; set; } = [];

    internal SubjectDistanceLimits? SubjectDistances
    {
        get; set;
    }

    internal IReadOnlyDictionary<string, PhotographSharpnessMap>? DepthSharpness
    {
        get; set;
    }

    public ProjectData ProcessingProject
    {
        get; private set;
    }

    internal void UseRectifiedImages(string alignment)
    {
        var path = Store.PathFor(alignment + "/calibration.json");
        if (!File.Exists(path))
        {
            return;
        }

        // Keep the persisted run snapshot and subsequent source validation in original image coordinates.
        var calibration = jsonCodec.Read<LensCalibration>(path);
        ProcessingProject = jsonCodec.Clone(Run.Snapshot);
        var photos = ProcessingProject.Images.ToDictionary(photo => photo.Id);
        for (var i = 0; i < calibration.ImageIds.Count; i++)
        {
            var id = calibration.ImageIds[i];
            var photo = photos[id];
            photo.Source = $"{alignment}/rectified-{i}.jpg";
            photo.SourceHash = calibration.SourceHashes[id];
            photo.FocalPixels = calibration.RectifiedFocalPixels;
            photo.FocalSource = "Joint radial calibration, rectified image";
        }

        Images = Images.Select(photo => photos[photo.Id]).ToList();
    }

    public string Artifact(string stage) => Run.Artifacts[stage];

    public T ReadArtifact<T>(string stage, string file) => jsonCodec.Read<T>(Store.PathFor(Artifact(stage) + "/" + file));

    public ReconstructionScene Scene() => ReadData<ReconstructionScene>(Store.PathFor(Artifact("alignment") + "/scene.json"));

    public List<string> DepthUnits() => ReadArtifact<List<string>>("depth", "units.json");

    public List<DepthMap> DepthMaps(IReadOnlyList<string> units, Action<int>? loading = null, SubjectCoverage? coverage = null)
    {
        var maps = new List<DepthMap>(units.Count);
        foreach (var unit in units)
        {
            Cancellation.ThrowIfCancellationRequested();
            loading?.Invoke(maps.Count);
            var map = ReadData<DepthMap>(Store.PathFor(unit + "/depth.json"));
            maps.Add(SubjectDistanceFilter.ForGeometry(map, coverage));
        }

        return maps;
    }

    internal ComputeScope? BeginComputeScope() => compute?.BeginScope(ComputeBudgetBytes);

    public string Build(string stage, object inputs, Action<string> action, Func<ProcessingMetadata>? metadata = null,
        string? algorithmVersion = null, IReadOnlyList<object>? compatibleInputs = null, IEnumerable<string?>? sources = null, PendingCheckpoint? pending = null)
    {
        var owner = CheckpointStage.Owner(stage);
        if (Run.Snapshot.StageRevisions.TryGetValue(owner, out var resetRevision))
        {
            inputs = new Dictionary<string, object?>
            {
                ["resetRevision"] = resetRevision,
                ["inputs"] = inputs
            };
            compatibleInputs = compatibleInputs?.Select(compatible => (object)new Dictionary<string, object?>
            {
                ["resetRevision"] = resetRevision,
                ["inputs"] = compatible
            }).ToArray();
        }

        using var performance = Trace.Begin(stage, PerformanceSpanKind.Checkpoint, PerformanceBackend.Mixed, owner);
        using var computeScope = BeginComputeScope();
        var reused = true;
        if (metadata == null)
        {
            metadata = () => new ProcessingMetadata
            {
                SourceArtifacts = sources?.OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList() ?? [],
                Executions = RunComputeReporting.Describe(Run.Snapshot.Settings.ComputeBackend, stage, computeScope)
            };
        }
        else
        {
            var sourceMetadata = metadata;
            metadata = () =>
            {
                var result = sourceMetadata();
                RunComputeReporting.Append(Run.Snapshot.Settings.ComputeBackend, stage, computeScope, result.Executions);

                return result;
            };
        }

        string artifact;
        try
        {
            artifact = checkpoints.Build(Store, stage, inputs, directory =>
            {
                reused = false;
                action(directory);
            }, Cancellation, Report, metadata, algorithmVersion, compatibleInputs, pending);
            performance?.Complete(reused ? PerformanceStatus.Reused : PerformanceStatus.Completed);
        }
        catch (OperationCanceledException)
        {
            performance?.Complete(PerformanceStatus.Cancelled);
            throw;
        }
        catch
        {
            performance?.Complete(PerformanceStatus.Failed);
            throw;
        }

        if (pending == null)
        {
            publisher.Record(stage, artifact, reused);
        }
        else
        {
            pending.OnReport(() => publisher.Record(stage, artifact, reused));
        }

        return artifact;
    }

    public void Publish(string stage, string artifact) => publisher.Publish(stage, artifact);

    public void PublishPreview(string stage, string artifact) => publisher.Publish(stage, artifact, preview: true);

    public void ReportOperation(string stage, OperationProgress progress)
    {
        lock (reportGate)
        {
            if (!progressFilter.Accept(stage, progress, progressClock.Elapsed))
            {
                return;
            }

            Trace.Operation(progress);
            Report("stageProgress", new Dictionary<string, object?>
            {
                ["stage"] = stage,
                ["operation"] = progress.Operation,
                ["steps"] = progress.Steps,
                ["stepIndex"] = progress.StepIndex,
                ["stageSteps"] = progress.StageSteps,
                ["stageStepIndex"] = progress.StageStepIndex,
                ["message"] = progress.Message,
                ["completed"] = progress.Completed,
                ["total"] = progress.Total,
                ["unit"] = progress.Unit
            });
        }
    }

    public void ReportProgress(string stage, string message, int? completed = null, int? total = null, string? unit = null)
    {
        lock (reportGate)
        {
            if (completed.HasValue && !progressFilter.Accept(stage, new OperationProgress("", message, completed, total), progressClock.Elapsed))
            {
                return;
            }

            Report("stageProgress", new Dictionary<string, object?>
            {
                ["stage"] = stage,
                ["message"] = message,
                ["completed"] = completed,
                ["total"] = total,
                ["unit"] = unit ?? (stage == "matching" ? "image pairs" : stage is "features" or "depth" ? "images" : "items")
            });
        }
    }

    public void BeginStep(string stage, string[] steps, int stepIndex, int? total = null)
    {
        ReportOperation(stage, new OperationProgress(steps[stepIndex],
            $"{steps[stepIndex]} · step {stepIndex + 1} of {steps.Length}", 0, total,
            stepIndex == steps.Length - 1 ? "results" : "images")
        {
            Steps = steps,
            StepIndex = stepIndex
        });
    }

    public void Start()
    {
        recorder.Start(Trace.BeginRun(Run.Id, Run.Target, traceMode));
        Run.Status = "running";
        Run.Error = null;
        publisher.SaveRun();
        Report("runStarted", new Dictionary<string, object?>
        {
            ["target"] = Run.Target,
            ["outputMode"] = OutputMode.ToString().ToLowerInvariant(),
            ["traceMode"] = traceMode.ToString().ToLowerInvariant(),
            ["revision"] = Run.Snapshot.Revision
        });
    }

    public void Complete()
    {
        recorder.Finish(PerformanceStatus.Completed);
        Run.Status = "completed";
        publisher.SaveRun();
        Report("runCompleted", new Dictionary<string, object?>
        {
            ["stage"] = Run.Target,
            ["artifacts"] = Run.Artifacts.ToDictionary(pair => pair.Key, pair => (object?)pair.Value)
        });
    }

    public void Cancel()
    {
        recorder.Finish(PerformanceStatus.Cancelled);
        Run.Status = "cancelled";
        publisher.SaveRun();
        Report("runCancelled", new Dictionary<string, object?>
        {
        });
    }

    public void Fail(Exception error)
    {
        recorder.Finish(PerformanceStatus.Failed);
        Run.Status = error is EchoException { ExitCode: 5 } ? "needs-input" : "failed";
        Run.Error = error.Message;
        publisher.SaveRun();
        Report("runFailed", new Dictionary<string, object?>
        {
            ["error"] = error.Message,
            ["details"] = error.ToString()
        });
    }

    public void Report(string type, Dictionary<string, object?> payload)
    {
        lock (reportGate)
        {
            journal.Append(type, payload);
        }
    }

    public void SaveTrace() => recorder.Save();
}
