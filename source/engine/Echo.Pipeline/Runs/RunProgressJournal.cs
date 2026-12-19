using Echo.Infrastructure;
using Echo.Models;
using Echo.Storage.Journals;

namespace Echo.Pipeline.Runs;

// RunContext serializes event writes, telemetry updates and disposal with its report lock.
internal sealed class RunProgressJournal : IDisposable
{
    private readonly RunData run;
    private readonly string eventsPath;
    private readonly string progressPath;
    private readonly Func<ResourceProgress> measureResources;
    private readonly IFileOperations fileOperations;
    private readonly Action<object>? output;
    private readonly RunEventRecordCodec eventCodec = new();
    private readonly RunProgressCodec progressCodec = new();
    private readonly HashSet<string> processingStages = new(StringComparer.Ordinal);
    private long sequence;
    private long lastProgressSave = long.MinValue;
    private long lastEventFlush = long.MinValue;
    private bool eventsPending;
    private BinaryJournal<RunEvent>? eventWriter;

    public RunProgressJournal(string directory, RunData run, IFileOperations fileOperations,
        Action<object>? output, Func<ResourceProgress> measureResources)
    {
        this.run = run;
        this.fileOperations = fileOperations;
        this.output = output;
        this.measureResources = measureResources;
        eventsPath = Path.Combine(directory, "events.bin");
        progressPath = Path.Combine(directory, "progress.bin");
        var eventReader = new BinaryJournalReader<RunEvent>(eventCodec);
        using var events = eventReader.OpenRead(eventsPath);
        if (events != null)
        {
            sequence = eventReader.ReadLast(events)?.Sequence ?? 0;
        }
    }

    public void Dispose() => eventWriter?.Dispose();

    public void ClearProgress()
    {
        File.Delete(progressPath);
        lastProgressSave = long.MinValue;
    }

    public void Append(string type, Dictionary<string, object?> payload)
    {
        UpdateProgress(type, payload);

        var record = new RunEvent(++sequence, DateTimeOffset.UtcNow, run.Id, type, payload);
        eventWriter ??= new BinaryJournal<RunEvent>(eventsPath, eventCodec);
        eventWriter.Append(record, durable: false);
        eventsPending = true;
        FlushEventHistory(type is not ("stageProgress" or "resourceProgress"));
        output?.Invoke(record);
    }

    public void FlushEventHistory(bool force)
    {
        var now = Environment.TickCount64;
        var due = lastEventFlush == long.MinValue || now - lastEventFlush >= 250;
        if (eventsPending && (force || due))
        {
            eventWriter!.Flush(durable: false);
            lastEventFlush = now;
            eventsPending = false;
        }
    }

    private void UpdateProgress(string type, Dictionary<string, object?> payload)
    {
        if (type is "stageStarted" or "stageProgress" or "imageCheckpoint" or "pairCheckpoint")
        {
            var stage = payload.GetValueOrDefault("stage") as string ?? "";
            var reportedStage = stage;
            if (stage is "cloud-preview" or "features-preview" or "matching-preview" or "depth-preview")
            {
                return;
            }

            var matchingSemantics = stage is "semantic-image" or "semantics" && run.Progress?.Stage == "matching";
            stage = matchingSemantics ? "matching" : CheckpointStage.Owner(stage);
            if (type == "stageStarted")
            {
                processingStages.Add(stage);
            }

            var checking = !processingStages.Contains(stage);
            var previous = run.Progress?.Stage == stage ? run.Progress : null;
            var beginsChildCheckpoint = type == "stageStarted" && reportedStage != stage;
            if (beginsChildCheckpoint && previous?.Phase == "processing")
            {
                // Checkpoint plumbing must not erase the algorithm's useful
                // operation/counters or pretend another work item has finished.
                return;
            }

            var completed = Count("completed");
            var total = Count("total");
            var unit = payload.GetValueOrDefault("unit") as string ?? (stage == "matching" ? "image pairs" : "images");
            var operation = payload.GetValueOrDefault("operation") as string ?? previous?.Operation ?? "";
            var operationChanged = operation != previous?.Operation;
            var stageSteps = payload.GetValueOrDefault("stageSteps") as string[] ?? previous?.StageSteps ?? [];
            var stageStepIndex = payload.GetValueOrDefault("stageStepIndex") as int? ?? previous?.StageStepIndex;
            var steps = payload.GetValueOrDefault("steps") as string[] ?? (operationChanged ? [] : previous?.Steps ?? []);
            var reportedStep = payload.GetValueOrDefault("stepIndex") as int?;
            var stepIndex = reportedStep ?? (operationChanged ? null : previous?.StepIndex);
            var continuesStep = steps.Length > 0 && reportedStep == null;
            var uncounted = !completed.HasValue && !total.HasValue;
            var messageOnly = type == "stageProgress" && !payload.ContainsKey("operation") && uncounted;
            if (continuesStep || messageOnly)
            {
                completed ??= previous?.Completed;
                total ??= previous?.Total;
                if (messageOnly)
                {
                    unit = previous?.Unit ?? unit;
                }
            }

            var started = operation == previous?.Operation ? previous.OperationStarted : DateTimeOffset.UtcNow;
            run.Progress = new RunProgress
            {
                Steps = steps,
                StepIndex = stepIndex,
                StageSteps = stageSteps,
                StageStepIndex = stageStepIndex,
                Resources = previous?.Resources ?? measureResources(),
                Operation = operation,
                OperationStarted = started,
                Unit = unit,
                Stage = stage,
                Phase = checking ? "checking" : "processing",
                Completed = completed,
                Total = total,
                Message = payload.GetValueOrDefault("message") as string ?? (completed.HasValue
                    ? checking ? $"Reusing saved {stage}: {completed:N0} of {total:N0} {unit} checked."
                        : $"{completed:N0} / {total:N0} {unit} completed"
                    : "Processing saved inputs…")
            };
            var completedOperation = total.HasValue && completed >= total;
            SaveProgress(operationChanged || completedOperation || previous == null);
        }

        long? Count(string key) => payload.GetValueOrDefault(key) switch
        {
            int value => value,
            long value => value,
            _ => null
        };
    }

    public void SaveProgress(bool force)
    {
        var now = Environment.TickCount64;
        if (!force && lastProgressSave != long.MinValue && now - lastProgressSave < 1000)
        {
            return;
        }
        // The event journal is the incremental history. Polling only needs this
        // small latest-value snapshot, not another copy of every source photo.
        var progress = run.Progress!;
        fileOperations.AtomicSnapshot(progressPath, stream => progressCodec.Write(stream, progress));
        lastProgressSave = now;
    }
}
