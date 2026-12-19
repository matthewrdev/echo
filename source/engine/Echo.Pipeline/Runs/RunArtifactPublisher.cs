using System.Diagnostics;
using Echo.Models;
using Echo.Projects;
using Echo.Telemetry;

namespace Echo.Pipeline.Runs;

internal sealed class RunArtifactPublisher : IDisposable
{
    private readonly RunProcessingJournal processing;
    private readonly IProjectStore store;
    private readonly RunData run;
    private readonly RunProgressJournal journal;
    private readonly object reportGate;
    private readonly IPerformanceTrace trace;
    private readonly Func<RunOutputMode> outputMode;

    public RunArtifactPublisher(IProjectStore store,
        RunData run,
        RunProgressJournal journal,
        object reportGate,
        IPerformanceTrace trace,
        Func<RunOutputMode> outputMode)
    {
        processing = new RunProcessingJournal(store.PathFor($"runs/{run.Id}"));
        this.store = store;
        this.run = run;
        this.journal = journal;
        this.reportGate = reportGate;
        this.trace = trace;
        this.outputMode = outputMode;
    }

    public void Record(string stage, string artifact, bool reused)
    {
        var reference = new ArtifactProcessingReference
        {
            Stage = stage,
            Reused = reused,
            MetadataPath = artifact + "/processing.json",
            ProvenanceStatus = "recorded"
        };
        var payload = new Dictionary<string, object?>
        {
            ["stage"] = stage,
            ["artifact"] = artifact,
            ["processing"] = RunEventValues.Processing(reference)
        };

        var queued = Stopwatch.GetTimestamp();
        long admitted;
        lock (reportGate)
        {
            admitted = Stopwatch.GetTimestamp();
            processing.Append(artifact, reference);
            journal.Append("artifactProcessing", payload);
        }

        var finished = Stopwatch.GetTimestamp();
        trace.Measurement("Artifact reporting lock wait", Stopwatch.GetElapsedTime(queued, admitted).TotalMilliseconds, "ms");
        trace.Measurement("Artifact reporting lock held", Stopwatch.GetElapsedTime(admitted, finished).TotalMilliseconds, "ms");
    }

    public void Publish(string stage, string artifact, bool preview = false)
    {
        lock (reportGate)
        {
            var repeatedPreview = preview && run.Artifacts.GetValueOrDefault(stage) == artifact;
            if (!repeatedPreview)
            {
                run.Artifacts[stage] = artifact;
                if (outputMode() == RunOutputMode.Final && run.Status == "running")
                {
                    // Later stages need these references. The terminal state persists them together.
                    return;
                }

                SaveRun();
            }

            journal.Append("checkpoint", new Dictionary<string, object?>
            {
                ["stage"] = stage,
                ["artifact"] = artifact
            });
        }
    }

    public void SaveRun()
    {
        processing.Flush();
        run.ProcessingMetadataFile = processing.Exists ? RunProcessingJournal.FileName : null;
        store.SaveRun(run);
        journal.ClearProgress();
    }

    public void Dispose() => processing.Dispose();
}
