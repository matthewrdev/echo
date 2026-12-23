using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Pipeline;
using Echo.Projects;
using Echo.Storage.Journals;

namespace Echo.Cli.Commands.Processing;

public sealed class RunCommand : ICliCommand
{
    private readonly IProjectStoreFactory storeFactory;
    private readonly ICommandOutput output;
    private readonly IHumanCommandOutput humanOutput;
    private readonly IFileOperations fileOperations;
    private readonly IProcessor processor;
    private readonly IRunStateRecovery runStateRecovery;
    private readonly IJsonCodec json;
    private readonly HostedRun? hosted;

    public RunCommand(IProjectStoreFactory storeFactory,
        ICommandOutput output,
        IHumanCommandOutput humanOutput,
        IFileOperations fileOperations,
        IProcessor processor,
        IRunStateRecovery runStateRecovery,
        IJsonCodec json, HostedRun? hosted = null)
    {
        this.storeFactory = storeFactory;
        this.output = output;
        this.humanOutput = humanOutput;
        this.fileOperations = fileOperations;
        this.processor = processor;
        this.runStateRecovery = runStateRecovery;
        this.json = json;
        this.hosted = hosted;
    }

    public IReadOnlyCollection<string> Names => ["run"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("run start",
            "--project PATH run start [--target STAGE] [--settings FILE] [--artifact ID] [--alpha-scene-graph] [--events human|ndjson|none] [--json] [--headless] [--outputs full|stages|final] [--trace summary|detailed]\n    [--colour-tuning on|off|0..1] [--edge-softening on|off|0..16] [--lens-flare-correction on|off]\n    [--subject-distance auto|off|METRES]\n    [--boundary-trim off|conservative|aggressive|subject|subject-and-surroundings]\n    [--packing-ratio auto|1:1|1:2|1:4] [--reuse-islands on|off] [--reuse-colour-tolerance 0..32] [--reuse-variation-tolerance 0..64]",
            "Start a run for the default artefact, or select one with --artifact ID, without changing saved settings. Scene graph runs require --alpha-scene-graph. --settings FILE replaces the settings for this run only. Explicit run options apply on top of the file. The default target is alignment.\nStages are features, matching, alignment, depth, cloud, fusion, mesh, texture and export.\n--outputs full shows live previews; stages publishes completed stages only; final publishes stage results together when the run ends. All modes keep resumable checkpoints and final outputs. The desktop project control is used when omitted. --headless suppresses live previews.\n--trace summary (default) aggregates stereo batch timings with less overhead; detailed retains individual batch spans up to the trace limit. Summary mode omits batch overlap and concurrency measurements. Trace detail does not affect reconstruction quality or checkpoint reuse.\nHuman-readable output is the default (--events human): stage transitions and progress updates at most every five seconds per stage and a short result summary. Use --events ndjson for machine events or --events none for quiet output. Progress goes to stderr; --json keeps the final result as JSON on stdout.\n--boundary-trim applies to single models. off keeps the perimeter, conservative removes weak edges, aggressive trims deeper and may lose narrow features, subject crops to overlapping camera views, and subject-and-surroundings (new project default) keeps additional terrain around that subject.\nTexture defaults are 0.5 colour tuning and 4 pixels of edge softening. New projects use automatic packing with a grid up to 2048 pixels. --packing-ratio selects packing-grid pixels per output-atlas pixels: 1:1 uses full resolution, 1:2 half and 1:4 quarter. Finer grids cost more time and memory; atlas output size is unchanged. Island reuse is off for new projects. Enable it to share matching colours and small patterns, including rotated matches. Defaults: average colour tolerance 3 (0–32) and detail tolerance 6 (0–64), in RGB channel levels. High-priority islands remain unique; photo restoration and lens flare correction skip reuse."),
        new("run resume",
            "--project PATH run resume RUN_ID [--events human|ndjson|none] [--json] [--headless] [--outputs full|stages|final] [--trace summary|detailed]",
            "Resume from saved checkpoints using the original inputs. Progress and the result summary are human-readable by default. Use --json for the final JSON result, --events ndjson for machine events, or --events none for quiet output."),
        new("run list",
            "--project PATH run list",
            "List saved runs."),
        new("run status",
            "--project PATH run status [RUN_ID] [--events human] [--json]",
            "Read the run status. The default is latest."),
        new("run cancel",
            "--project PATH run cancel [RUN_ID]",
            "Request cancellation. The default is latest."),
        new("run events",
            "--project PATH run events [RUN_ID] [--events human] [--json]",
            "Read saved run events. The default is latest."),
    ];

    public int Execute(Arguments args)
    {
        var action = args.Word(1, "");
        ValidateArguments(args, action);
        var projectPath = args.Get("project", null)
            ?? throw new EchoException("--project PATH is required.", 2);
        var store = storeFactory.Open(projectPath);
        store.Load();

        if (hosted != null && action is "start" or "resume")
        {
            return hosted.Execute(store, args);
        }

        switch (action)
        {
            case "start":
                ExecuteRun(store, args, resumeId: null);
                break;
            case "resume":
                ExecuteRun(store, args, args.RequiredWord(2));
                break;
            case "status":
                runStateRecovery.Recover(store);
                WriteResult(store, args, store.GetRun(args.Word(2, "latest")));
                break;
            case "list":
                runStateRecovery.Recover(store);
                output.Write(store.ListRuns());
                break;
            case "cancel":
                CancelRun(store, args.Word(2, "latest"));
                break;
            case "events":
                WriteEvents(store, args);
                break;
            default:
                throw new EchoException("Unknown run action. Use --help.", 2);
        }

        return 0;
    }

    private void ValidateArguments(Arguments args, string action)
    {
        var validReadOptions = args.Options.Keys.All(key => key is "project" or "json" or "events")
            && (!args.Options.ContainsKey("events") || args.IsHuman);
        var valid = action switch
        {
            "start" => args.Words.Count == 2 && args.Options.Keys.All(key => key is "project" or "revision" or "project-id" or "target"
                or "settings" or "artifact" or "alpha-scene-graph" or "events" or "headless" or "outputs" or "trace" or "colour-tuning" or "edge-softening" or "lens-flare-correction" or "subject-distance" or "boundary-trim" or "json"
                or "packing-ratio" or "reuse-islands" or "reuse-colour-tolerance" or "reuse-variation-tolerance"),
            "resume" => args.Words.Count == 3 && args.Options.Keys.All(key => key is "project" or "events" or "headless" or "outputs" or "trace" or "json"),
            "list" => args.Words.Count == 2 && args.Options.Keys.All(key => key is "project" or "json"),
            "status" or "events" => args.Words.Count <= 3 && validReadOptions,
            "cancel" => args.Words.Count <= 3 && args.Options.Keys.All(key => key is "project" or "json"),
            _ => false
        };
        if (!valid)
        {
            throw new EchoException("Invalid run arguments. Use run --help.", 2);
        }
    }

    private void ExecuteRun(IProjectStore store, Arguments args, string? resumeId)
    {
        var settingsFile = args.Get("settings", null);
        var settings = settingsFile == null ? null : json.Read<Settings>(settingsFile);
        var artifactId = args.Get("artifact", null);
        if (resumeId == null)
        {
            var project = store.Load();
            var changed = args.Get("revision", null) is string revision && revision != project.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var replaced = args.Get("project-id", null) is string expected && expected != project.Id;
            if (changed || replaced)
            {
                throw new EchoException("The queued project changed. Review its settings before resubmitting.", 2);
            }

            var artifact = ProjectArtifactSelection.Resolve(project, artifactId);
            var effective = settings ?? artifact.Settings ?? project.Settings;
            if (effective.ProcessingKind == ProcessingKind.Lod && !args.Options.ContainsKey("alpha-scene-graph"))
            {
                throw new EchoException("Scene graph processing is an alpha feature. Enable it with --alpha-scene-graph.", 2);
            }
        }

        var traceMode = args.Get("trace", "summary") switch
        {
            "summary" => PerformanceTraceMode.Summary,
            "detailed" => PerformanceTraceMode.Detailed,
            _ => throw new EchoException("--trace must be summary or detailed.", 2)
        };
        var outputMode = args.Get("outputs", null) switch
        {
            null => (RunOutputMode?)null,
            "full" => RunOutputMode.Full,
            "stages" => RunOutputMode.Stages,
            "final" => RunOutputMode.Final,
            _ => throw new EchoException("--outputs must be full, stages or final.", 2)
        };
        if (outputMode == RunOutputMode.Full && args.Options.ContainsKey("headless"))
        {
            throw new EchoException("--headless cannot be combined with --outputs full.", 2);
        }

        var textureOptions = TextureRunOptionParser.Parse(args);
        var subjectDistanceOptions = SubjectDistanceRunOptionParser.Parse(args);
        var boundaryTrim = BoundaryTrimRunOptionParser.Parse(args);
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancel;
        try
        {
            var silent = args.Get("events", null) == "none";
            Action<object>? report = args.IsHuman ? humanOutput.CreateProgress().Report
                : silent ? null : value => output.Progress(value, args.IsNdjson);
            var run = processor.Execute(
                store,
                args.Get("target", "alignment")!,
                cancellation.Token,
                resumeId,
                report,
                textureOptions,
                subjectDistanceOptions,
                headless: args.Options.ContainsKey("headless"),
                settings: settings,
                artifactId: artifactId,
                outputMode: outputMode,
                traceMode: traceMode,
                boundaryTrim: boundaryTrim);
            var writeResult = !silent || args.Options.ContainsKey("json");
            if (!args.IsNdjson && writeResult)
            {
                WriteResult(store, args, run);
            }
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }
    }

    private void CancelRun(IProjectStore store, string id)
    {
        var run = store.GetRun(id);
        if (run.Status != "running")
        {
            throw new EchoException("Run is not active.");
        }

        fileOperations.AtomicBytes(store.PathFor($"runs/{run.Id}/cancel"), [1]);
        runStateRecovery.Recover(store);
        output.Write(new
        {
            runId = run.Id,
            cancellationRequested = true
        });
    }

    private void WriteResult(IProjectStore store, Arguments args, RunData run)
    {
        if (args.IsHuman && !args.Options.ContainsKey("json"))
        {
            humanOutput.Write(run, store.Root);
        }
        else
        {
            output.Write(run);
        }
    }

    private void WriteEvents(IProjectStore store, Arguments args)
    {
        var run = store.GetRun(args.Word(2, "latest"));
        var humanProgress = args.IsHuman ? humanOutput.CreateProgress() : null;
        var reader = new BinaryJournalReader<RunEvent>(new RunEventRecordCodec());
        using var log = reader.OpenRead(store.PathFor($"runs/{run.Id}/events.bin"));
        if (log != null)
        {
            foreach (var entry in reader.Read(log))
            {
                if (humanProgress != null)
                {
                    humanProgress.Report(entry);
                }
                else
                {
                    output.Progress(entry, ndjson: true);
                }
            }
        }

        if (args.IsHuman)
        {
            WriteResult(store, args, run);
        }
    }
}
