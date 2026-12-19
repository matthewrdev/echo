using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline;
using Echo.Pipeline.Artifacts;
using Echo.Pipeline.Semantics;
using Echo.Projects;
using Echo.Resources;
using Echo.SceneSemantics;
using Echo.Telemetry;

namespace Echo.Cli.Commands.Processing;

public sealed class PreflightCommand : ICliCommand
{
    private readonly IProjectStoreFactory stores;
    private readonly IProcessingResourcePlanner resources;
    private readonly IPerformanceTraceStore traces;
    private readonly IArtifactStorageService storage;
    private readonly IJsonCodec json;
    private readonly IProcessor processor;
    private readonly ICloudSemanticGridStore grids;
    private readonly ISemanticModelProvider models;
    private readonly ISceneSegmenter segmenter;
    private readonly ICommandOutput output;

    public PreflightCommand(IProjectStoreFactory stores, IProcessingResourcePlanner resources, IPerformanceTraceStore traces,
        IArtifactStorageService storage, IJsonCodec json, IProcessor processor, ICloudSemanticGridStore grids,
        ISemanticModelProvider models, ISceneSegmenter segmenter, ICommandOutput output)
    {
        this.stores = stores;
        this.resources = resources;
        this.traces = traces;
        this.storage = storage;
        this.json = json;
        this.processor = processor;
        this.grids = grids;
        this.models = models;
        this.segmenter = segmenter;
        this.output = output;
    }

    public IReadOnlyCollection<string> Names => ["preflight"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("preflight objects", "--project PATH preflight objects --image-id ID [--run RUN_ID]",
            "Return a single-photo mask using cached ADE20K weights. Labels are base64 row-major bytes, 0 background, 1 people, 2 vehicles. Supply a run for editable sparse-point exclusions."),
        new("preflight vegetation", "--project PATH preflight vegetation [--run RUN_ID]",
            "Suggest up to 16 editable vegetation exclusion boxes from a saved run’s cloud labels. Review before adding to exclusionRegions."),
        new("preflight", "--project PATH preflight [--artifact ID]",
            "Check selected photographs and resource budgets. Estimate full export time from matching complete traces and explain the latest failure.")
    ];

    public int Execute(Arguments args)
    {
        if (args.Words.Count == 2 && args.Words[1] == "objects")
        {
            return Objects(args);
        }

        if (args.Words.Count == 2 && args.Words[1] == "vegetation")
        {
            return Vegetation(args);
        }

        if (args.Words.Count != 1 || args.Options.Keys.Any(key => key is not ("project" or "artifact")))
        {
            throw new EchoException("Use --project PATH preflight [--artifact ID].", 2);
        }

        var store = stores.Open(args.Get("project", null) ?? throw new EchoException("--project PATH is required.", 2));
        var project = store.Load();
        var artifact = ProjectArtifactSelection.Resolve(project, args.Get("artifact", null));
        project.Settings = artifact.Settings ?? project.Settings;
        ProjectArtifactSelection.ApplyImages(project, artifact);
        ProjectArtifactSelection.ApplyPolygon(project, artifact);

        var photos = project.Images.Where(photo => photo.Enabled && !photo.Discarded).ToArray();
        var plan = resources.Plan(project.Settings);
        var scratch = resources.ScratchBudget(store.Root, plan.DiskBytes);
        var depthBytes = photos.Sum(photo => MapBytes(photo, project.Settings.DepthWidth));
        var history = History(store, project, artifact.Id);
        var limited = resources.Hardware.MemoryBytes < (32L << 30) || plan.MemoryBytes < (16L << 30);
        var small = photos.Count(photo => photo.Width <= 1024) > photos.Length / 2;
        var fast = limited || small || photos.Length >= 500;
        output.Write(new
        {
            schemaVersion = 1,
            projectId = project.Id,
            project.Revision,
            artifactId = artifact.Id,
            enabledPhotos = photos.Length,
            locatedPhotos = photos.Count(photo => photo.Gps != null),
            memoryBudgetBytes = plan.MemoryBytes,
            scratchBudgetBytes = scratch,
            estimatedDepthMapBytes = depthBytes,
            estimateBasis = "Depth and confidence for every selected photo. Other artifacts and temporary files require additional space.",
            suggestedFirstPass = fast ? "fast" : "balanced",
            warnings = Warnings(photos, project.Settings),
            history
        });
        return 0;
    }

    private int Objects(Arguments args)
    {
        if (args.Options.Keys.Any(key => key is not ("project" or "run" or "image-id")))
        {
            throw new EchoException("Use --project PATH preflight objects --image-id ID [--run RUN_ID].", 2);
        }

        var store = stores.Open(args.Get("project", null) ?? throw new EchoException("--project PATH is required.", 2));
        var project = store.Load();
        var run = args.Get("run", null) is string requested ? store.GetRun(requested) : null;
        var imageId = args.Get("image-id", null) ?? throw new EchoException("--image-id is required.", 2);
        var photo = (run?.Snapshot ?? project).Images.SingleOrDefault(image => image.Id == imageId)
            ?? throw new EchoException("Unknown source photograph.", 2);
        var path = models.FindVerified(CancellationToken.None)
            ?? throw new EchoException("The verified Echo scene classification model is not available in the local cache.", 3);
        using var session = segmenter.Open(path, ComputeBackend.Cpu);
        var mask = session.SegmentObjects(store.PathFor(photo.Source), CancellationToken.None);
        IReadOnlyList<ExclusionRegion> boxes = [];
        if (run != null && run.Artifacts.TryGetValue("alignment", out var alignment))
        {
            var scene = json.Read<ReconstructionScene>(store.PathFor(alignment + "/scene.json"));
            boxes = ObjectMaskProjection.Suggest(photo, mask, scene.Points);
        }

        output.Write(new
        {
            schemaVersion = 1,
            imageId,
            runId = run?.Id,
            mask,
            personPixels = mask.Labels.Count(value => value == 1),
            vehiclePixels = mask.Labels.Count(value => value == 2),
            exclusionRegions = boxes
        });
        return 0;
    }

    private int Vegetation(Arguments args)
    {
        if (args.Options.Keys.Any(key => key is not ("project" or "run")))
        {
            throw new EchoException("Use --project PATH preflight vegetation [--run RUN_ID].", 2);
        }

        var store = stores.Open(args.Get("project", null) ?? throw new EchoException("--project PATH is required.", 2));
        store.Load();
        var run = store.GetRun(args.Get("run", "latest")!);
        if (!run.Artifacts.TryGetValue("cloud-semantics", out var folder))
        {
            throw new EchoException("No dense cloud labels available. Enable vegetation optimisation and process through mesh.", 3);
        }

        var grid = grids.Read(store.PathFor(folder + "/grid.bin"), CancellationToken.None);
        output.Write(new
        {
            schemaVersion = 1,
            runId = run.Id,
            exclusionRegions = VegetationMaskSuggestions.Boxes(grid)
        });
        return 0;
    }

    private PreflightHistory History(IProjectStore store, ProjectData project, string artifactId)
    {
        var history = new PreflightHistory();
        var matching = new HashSet<string>();
        var durations = new List<double>();
        var settings = json.Encode(project.Settings);
        var input = project.Images.Where(photo => photo.Enabled).ToArray();
        foreach (var summary in store.ListRuns().OrderByDescending(item => item.Created))
        {
            if (summary.Status != "failed" && (summary.Status != "completed" || summary.Target != "export"))
            {
                continue;
            }

            var run = store.GetRun(summary.Id);
            if ((run.Snapshot.Catalog.ActiveArtifactId ?? "default") != artifactId)
            {
                continue;
            }

            if (run.Status == "failed")
            {
                if (history.FailureRunId == null)
                {
                    history.FailureRunId = run.Id;
                    history.Failure = run.Error;
                    history.Advice = Advice(run.Error ?? "");
                }

                continue;
            }

            var previous = run.Snapshot.Images.Where(photo => photo.Enabled);
            var sameInputs = input.Select(photo => photo.Id).SequenceEqual(previous.Select(photo => photo.Id))
                && input.Select(photo => photo.SourceHash).SequenceEqual(previous.Select(photo => photo.SourceHash));
            if (!sameInputs || settings != json.Encode(run.Snapshot.Settings))
            {
                continue;
            }

            matching.Add(run.Id);
            AddDurations(store.PathFor("runs/" + run.Id), durations);
        }

        if (matching.Count > 0)
        {
            var files = storage.Inspect(store).Artifacts;
            history.EstimatedArtifactBytes = matching.Select(id => files.Where(item => item.Runs.Contains(id)).ToList())
                .Where(items => items.Any(item => item.Stage == "export"))
                .Select(items => (long?)items.Sum(item => item.Bytes)).Max();
        }

        durations.Sort();
        history.TraceCount = durations.Count;
        if (durations.Count > 0)
        {
            history.EstimatedMilliseconds = (durations[(durations.Count - 1) / 2] + durations[durations.Count / 2]) / 2;
        }

        return history;
    }

    private void AddDurations(string directory, List<double> durations)
    {
        foreach (var attempt in traces.List(directory))
        {
            var complete = attempt.Target == "export" && attempt.Status == PerformanceStatus.Completed;
            var compatible = attempt.Environment?.LogicalProcessors == resources.Hardware.Processors && attempt.DroppedSpans == 0;
            if (!complete || !compatible)
            {
                continue;
            }

            var document = traces.Read(directory, attempt.Id);
            var reused = document.Statistics.Any(item => item.Kind == PerformanceSpanKind.Checkpoint && item.ReusedCount > 0);
            var stages = document.Spans.Where(span => span.Kind == PerformanceSpanKind.Stage && span.Status == PerformanceStatus.Completed)
                .Select(span => span.Stage).ToHashSet();
            var valid = double.IsFinite(attempt.DurationMilliseconds) && attempt.DurationMilliseconds > 0;
            var fullAttempt = valid && !reused;
            if (fullAttempt && processor.Stages.All(stages.Contains))
            {
                durations.Add(attempt.DurationMilliseconds);
            }
        }
    }

    private long MapBytes(Photo photo, int width)
    {
        if (photo.Width <= 0 || photo.Height <= 0)
        {
            return 0;
        }

        var scaled = Math.Min(width, photo.Width);
        var height = (long)Math.Ceiling(photo.Height * (double)scaled / photo.Width);
        return checked(scaled * height * 2 * sizeof(float));
    }

    private List<string> Warnings(Photo[] photos, Settings settings)
    {
        var result = new List<string>();
        if (photos.Length < 3)
        {
            result.Add("Add at least three overlapping photographs for a first preview.");
        }

        if (!photos.Any(photo => photo.Gps != null))
        {
            result.Add("No photo GPS. Check surveyed control before relying on geographic coordinates.");
        }

        bool InvalidCamera(Photo photo)
        {
            var missingDimensions = photo.Width <= 0 || photo.Height <= 0;
            return missingDimensions || photo.FocalPixels <= 0;
        }

        if (photos.Any(InvalidCamera))
        {
            result.Add("Check image dimensions and focal lengths before alignment.");
        }

        var hashes = photos.Select(photo => photo.SourceHash).Where(hash => !string.IsNullOrEmpty(hash)).ToList();
        var duplicates = hashes.Count - hashes.Distinct().Count();
        if (duplicates > 0)
        {
            result.Add($"Review {duplicates} exact duplicates.");
        }

        if (settings.MatchAllPairs && photos.Length > 100)
        {
            result.Add($"Exhaustive matching compares {photos.LongLength * (photos.Length - 1) / 2} pairs. Consider a shortlist.");
        }

        return result;
    }

    private string Advice(string error)
    {
        bool Mentions(params string[] terms) => terms.Any(term => error.Contains(term, StringComparison.OrdinalIgnoreCase));
        if (Mentions("enable at least", "too few images"))
        {
            return "Enable at least three overlapping photographs in the selected artifact and run a sparse preview.";
        }

        if (Mentions("no space", "disk budget", "disk space", "disk full"))
        {
            return "Review free disk space and the scratch budget before resuming.";
        }

        if (Mentions("out of memory", "outofmemory", "memory budget", "mib is available"))
        {
            return "Review the RAM budget and lower the depth width for a first pass.";
        }

        if (Mentions("permission denied", "access denied", "read-only"))
        {
            return "Check access to originals, project files and the output volume.";
        }

        if (Mentions("unregistered", "triangulat", "register cameras", "insufficient matches", "overlap", "camera alignment"))
        {
            return "Inspect unplaced cameras and add overlapping photographs between disconnected groups.";
        }

        return "Review the saved run error and processing events before retrying.";
    }
}
