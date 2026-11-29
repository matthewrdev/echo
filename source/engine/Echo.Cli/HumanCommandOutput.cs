using Echo.Models;

namespace Echo.Cli;

public sealed class HumanCommandOutput : IHumanCommandOutput
{
    public HumanRunProgress CreateProgress() => new(Console.Error);

    public void Write(RunData run, string projectRoot)
    {
        Console.WriteLine($"Run {HumanRunText.Clean(run.Id)}: {HumanRunText.Clean(run.Status)} (target: {HumanRunText.Clean(run.Target)})");
        if (run.Status == "running" && run.Progress is { } progress)
        {
            Console.WriteLine(HumanRunText.Progress(progress.Stage, progress.Message, progress.Completed, progress.Total, progress.Unit));
        }

        if (run.Error is { Length: > 0 })
        {
            Console.WriteLine("Error: " + HumanRunText.Clean(run.Error));
        }

        if (run.Artifacts.TryGetValue(run.Target, out var artifact))
        {
            Console.WriteLine("Output: " + HumanRunText.Clean(Path.GetFullPath(artifact, projectRoot)));
        }
    }

    public void Error(string message, int exitCode)
    {
        var label = exitCode == 130 ? "Stopped" : "Error";
        Console.Error.WriteLine($"{label}: {HumanRunText.Clean(message)}");
    }
}
