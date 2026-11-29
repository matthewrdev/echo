using Echo.Models;

namespace Echo.Cli;

public sealed class HumanRunProgress
{
    private readonly TextWriter writer;
    private readonly object gate = new();
    private DateTimeOffset lastProgress;
    private string lastStage = "";
    private string lastLine = "";

    public HumanRunProgress(TextWriter writer)
    {
        this.writer = writer;
    }

    public void Report(object value)
    {
        if (value is not RunEvent entry)
        {
            return;
        }

        lock (gate)
        {
            var stage = Text(entry, "stage");
            switch (entry.Type)
            {
                case "runStarted":
                    writer.WriteLine($"Run {HumanRunText.Clean(entry.RunId)} → {Text(entry, "target")}");
                    lastStage = "";
                    lastLine = "";
                    break;
                case "warning":
                    writer.WriteLine("Warning: " + Text(entry, "message"));
                    break;
                case "stageStarted" when IsMainStage(stage):
                    writer.WriteLine(stage + ": starting");
                    break;
                case "artifactCommitted" when IsMainStage(stage):
                    writer.WriteLine(stage + ": complete");
                    break;
                case "artifactReused" when IsMainStage(stage):
                    writer.WriteLine(stage + ": reused saved result");
                    break;
                case "stageProgress":
                    WriteProgress(entry, stage);
                    break;
            }
        }
    }

    private void WriteProgress(RunEvent entry, string stage)
    {
        var throttled = stage == lastStage && entry.Timestamp - lastProgress < TimeSpan.FromSeconds(5);
        if (!IsMainStage(stage) || throttled)
        {
            return;
        }

        var line = HumanRunText.Progress(stage, Text(entry, "message"), Number(entry, "completed"), Number(entry, "total"), Text(entry, "unit"));
        if (line == lastLine)
        {
            return;
        }

        writer.WriteLine(line);
        lastStage = stage;
        lastLine = line;
        lastProgress = entry.Timestamp;
    }

    private bool IsMainStage(string stage) => stage is "features" or "matching" or "alignment" or "depth" or "cloud" or "fusion" or "mesh" or "texture" or "export";

    private string Text(RunEvent entry, string key) => HumanRunText.Clean(entry.Payload.GetValueOrDefault(key) as string ?? "");

    private long? Number(RunEvent entry, string key) => entry.Payload.GetValueOrDefault(key) switch
    {
        int value => value,
        long value => value,
        _ => null
    };
}
