using Echo.Resources;
using System.Diagnostics;
using System.Globalization;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.SurfaceCompletion;

public sealed class ProcessPoissonWorker : IPoissonWorker
{
    private readonly IProcessingResourcePlanner planner;

    public ProcessPoissonWorker(IProcessingResourcePlanner planner)
    {
        this.planner = planner;
    }

    public void Execute(string input, string output, int depth, CancellationToken cancellation,
        Action<string>? progress = null, ProcessingMemoryTracker? memory = null)
    {
        var executable = Path.Combine(AppContext.BaseDirectory, "echo-poisson");
        if (!File.Exists(executable))
        {
            throw new EchoException("The screened Poisson reconstruction worker is missing. Rebuild the processing application.", 5);
        }

        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add(input);
        start.ArgumentList.Add(output);
        start.ArgumentList.Add(depth.ToString(CultureInfo.InvariantCulture));
        // Bound the additional per-lane solver scratch. A standalone call
        // without a stage budget retains the original serial path.
        const int maximumWorkers = 4;
        var request = new ResourceRequest("Poisson solve", maximumWorkers, 16L << 20, maximumWorkers);
        using var lease = planner.Current?.TryAcquire(request, cancellation);
        var workers = lease?.Allocation.Workers ?? 1;
        start.ArgumentList.Add(workers.ToString(CultureInfo.InvariantCulture));

        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, message) =>
        {
            if (!string.IsNullOrWhiteSpace(message.Data))
            {
                progress?.Invoke(message.Data);
            }
        };
        process.Start();
        using var registration = memory?.RegisterWorker(process.Id);
        process.BeginOutputReadLine();
        var error = process.StandardError.ReadToEndAsync(cancellation);
        try
        {
            process.WaitForExitAsync(cancellation).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            process.WaitForExit();
            throw;
        }

        var details = error.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new EchoException($"Surface completion failed: {details.Trim()}", 5);
        }

    }
}
