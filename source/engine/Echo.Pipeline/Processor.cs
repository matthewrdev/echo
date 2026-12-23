using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Pipeline.Filtering;
using Echo.Projects;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Echo.Pipeline;

public sealed class Processor : IProcessor
{
    private readonly IReadOnlyList<IPipelineStage> stages;
    private readonly IRunContextFactory contextFactory;
    private readonly IFileOperations fileOperations;
    private readonly IJsonCodec json;
    private readonly IArtifactInputFilter inputFilters;
    private readonly ILogger<Processor> logger;

    public Processor(IEnumerable<IPipelineStage> stages,
        IRunContextFactory contextFactory,
        IFileOperations fileOperations,
        IJsonCodec json,
        IArtifactInputFilter inputFilters,
        ILogger<Processor>? logger = null)
    {
        this.stages = stages.OrderBy(stage => stage.Order).ToArray();
        this.contextFactory = contextFactory;
        this.fileOperations = fileOperations;
        this.json = json;
        this.inputFilters = inputFilters;
        this.logger = logger ?? NullLogger<Processor>.Instance;
    }

    public IReadOnlyList<string> Stages => stages.Select(stage => stage.Name).ToArray();

    /// <summary>Executes ordered stages through the requested target using a new or resumed run snapshot.</summary>
    public RunData Execute(IProjectStore store,
        string target,
        CancellationToken token,
        string? resumeId = null,
        Action<object>? output = null,
        TextureRunOptions? textureOptions = null,
        SubjectDistanceRunOptions? subjectDistanceOptions = null,
        bool headless = false,
        Settings? settings = null,
        string? artifactId = null,
        RunOutputMode? outputMode = null,
        PerformanceTraceMode traceMode = PerformanceTraceMode.Summary,
        BoundaryTrimMode? boundaryTrim = null)
    {
        if (resumeId != null && textureOptions != null)
        {
            throw new EchoException("Resume preserves its saved texture settings. Use run start to change colour tuning or edge softening.", 2);
        }

        if (resumeId != null && subjectDistanceOptions != null)
        {
            throw new EchoException("Resume preserves its saved subject distance settings. Use run start to change --subject-distance.", 2);
        }

        if (resumeId != null && boundaryTrim != null)
        {
            throw new EchoException("Resume preserves boundary trimming. Use run start to change --boundary-trim.", 2);
        }

        if (resumeId != null && settings != null)
        {
            throw new EchoException("Resume preserves its saved settings. Use run start to apply a settings file.", 2);
        }

        if (resumeId != null && artifactId != null)
        {
            throw new EchoException("Resume preserves its saved artefact. Use run start to choose another artefact.", 2);
        }

        using var lease = store.Lock("run");
        var run = resumeId == null
            ? CreateRun(store, target, artifactId)
            : store.GetRun(resumeId);

        if (!Stages.Contains(run.Target))
        {
            throw new EchoException("Unknown target: " + run.Target, 2);
        }

        if (run.StorageVersion != 3)
        {
            throw new EchoException("This run uses obsolete artifact storage. Start a new run to reprocess the source photographs.", 2);
        }

        if (settings != null)
        {
            run.Snapshot.Settings = json.Clone(settings);
        }

        if (resumeId == null)
        {
            var artifact = ProjectArtifactSelection.Resolve(run.Snapshot, artifactId);
            ProjectArtifactSelection.ApplyImages(run.Snapshot, artifact);
            ProjectArtifactSelection.ApplyPolygon(run.Snapshot, artifact);
        }

        textureOptions?.Apply(run.Snapshot.Settings);
        subjectDistanceOptions?.Apply(run.Snapshot.Settings);
        if (boundaryTrim.HasValue)
        {
            run.Snapshot.Settings.MeshBoundaryTrim = boundaryTrim.Value;
        }

        run.Snapshot.Settings.ApplySemanticMode();
        run.Snapshot.Settings.Validate();

        var cancelFile = store.PathFor($"runs/{run.Id}/cancel");
        if (File.Exists(cancelFile))
        {
            File.Delete(cancelFile);
        }

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var timer = new Timer(_ =>
        {
            if (File.Exists(cancelFile))
            {
                cancellation.Cancel();
            }
        }, null, 0, 200);
        var footprints = PrepareTerrain(store, run, resumeId != null, cancellation.Token);
        using var context = contextFactory.Create(store, run, cancellation.Token, output, headless, outputMode, traceMode);
        context.TerrainFootprints = footprints;
        context.Start();
        using var resourceMonitor = new RunResourceMonitor(context, cancellation);
        try
        {
            context.ReportProgress(run.Target, "Checking source photographs and reusable saved work before processing.");
            using (var validation = context.Trace.Begin("Validate source photographs", PerformanceSpanKind.Operation))
            {
                try
                {
                    ValidateSources(context);
                }
                catch (OperationCanceledException)
                {
                    validation?.Complete(PerformanceStatus.Cancelled);
                    throw;
                }
                catch
                {
                    validation?.Complete(PerformanceStatus.Failed);
                    throw;
                }
            }

            foreach (var stage in stages)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                ExecuteStage(context, stage);
                if (stage.Name == run.Target)
                {
                    resourceMonitor.Dispose();
                    if (resourceMonitor.Failure is Exception resourceError)
                    {
                        throw resourceError;
                    }

                    context.Complete();
                    return run;
                }
            }

            throw new EchoException("No processor was composed for target: " + run.Target);
        }
        catch (OperationCanceledException)
        {
            resourceMonitor.Dispose();
            if (resourceMonitor.Failure is Exception resourceError)
            {
                context.Fail(resourceError);
                throw resourceError;
            }

            context.Cancel();
            throw;
        }
        catch (Exception error)
        {
            resourceMonitor.Dispose();
            context.Fail(error);
            logger.LogError(error, "Processing run {RunId} failed", run.Id);
            throw;
        }
    }

    private void ExecuteStage(RunContext context, IPipelineStage stage)
    {
        using var span = context.Trace.Begin(stage.Name, PerformanceSpanKind.Stage, PerformanceBackend.Mixed, stage.Name);
        try
        {
            logger.LogDebug("Starting processing stage {Stage}", stage.Name);
            context.PrepareStageResources(stage.Name);
            using var resources = context.BeginResources(stage.Name);
            stage.Execute(context);
            context.ReleaseStageResources();
            span?.Complete();
        }
        catch (OperationCanceledException)
        {
            span?.Complete(PerformanceStatus.Cancelled);
            throw;
        }
        catch
        {
            span?.Complete(PerformanceStatus.Failed);
            throw;
        }
        finally
        {
            context.SaveTrace();
        }
    }

    private List<TerrainFootprint> PrepareTerrain(IProjectStore store, RunData run, bool resume, CancellationToken cancellation)
    {
        // Freeze the visibility decision with the run. Resume must not depend on a changed DEM.
        var path = store.PathFor($"runs/{run.Id}/terrain-visibility.json");
        if (resume)
        {
            return File.Exists(path) ? json.Read<List<TerrainFootprint>>(path) : [];
        }

        var artifact = ProjectArtifactSelection.Resolve(run.Snapshot, run.Snapshot.Catalog.ActiveArtifactId);
        var footprints = inputFilters.Apply(run.Snapshot, artifact, store.Root, cancellation);
        if (footprints.Count > 0)
        {
            fileOperations.AtomicJson(path, footprints);
        }

        return footprints;
    }

    private RunData CreateRun(IProjectStore store, string target, string? artifactId)
    {
        var snapshot = store.Load();
        var artifact = ProjectArtifactSelection.Resolve(snapshot, artifactId);
        snapshot.Settings = json.Clone(artifact.Settings ?? snapshot.Settings);
        snapshot.Catalog.ActiveArtifactId = artifact.Id;
        return new RunData
        {
            StorageVersion = 3,
            Id = Guid.NewGuid().ToString("N"),
            Snapshot = snapshot,
            Target = target
        };
    }

    private void ValidateSources(RunContext context)
    {
        if (context.Images.Count < 2)
        {
            throw new EchoException("Enable at least two images before running.");
        }

        foreach (var image in context.Images)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var path = context.Store.PathFor(image.Source);
            var sourceIsValid = File.Exists(path) && fileOperations.HashFile(path) == image.SourceHash;
            if (!sourceIsValid)
            {
                throw new EchoException($"Image source changed or is missing: {image.Name}. Reimport into a new project to preserve checkpoint provenance.");
            }
        }
    }
}
