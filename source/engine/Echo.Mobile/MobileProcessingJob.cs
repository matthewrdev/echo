using System.Diagnostics;
using System.Text.Json;

namespace Echo.Mobile;

public sealed class MobileProcessingJob : IDisposable
{
    private readonly IMobileProcessor processor;
    private readonly MobileAlignmentRequest request;
    private readonly CancellationTokenSource cancellation;
    private readonly object gate = new();
    private readonly MobileWorkPacing pacing;
    private readonly Stopwatch active = new();
    private readonly TimeSpan budget;
    private bool paused;
    private MobileJobStatus status = new("running", "Starting Echo engine");
    private Task? task;
    private bool userCancelled;

    public MobileProcessingJob(IMobileProcessor processor, MobileAlignmentRequest request, MobileWorkPacing pacing)
    {
        this.processor = processor;
        this.request = request;
        this.pacing = pacing;
        cancellation = new CancellationTokenSource();
        budget = TimeSpan.FromSeconds(Math.Clamp(request.Settings?.MaximumSeconds ?? 300, 60, 1800));
    }

    public void Start()
    {
        lock (gate)
        {
            if (task != null)
            {
                throw new InvalidOperationException("This preview has already started.");
            }

            if (!paused)
            {
                StartBudget();
            }

            task = Task.Run(Run);
        }
    }

    public MobileJobStatus Status()
    {
        lock (gate)
        {
            return status;
        }
    }

    public void Pause(bool paused)
    {
        SetDuty(paused ? 0 : 100);
    }

    public TimeSpan RemainingBudget
    {
        get
        {
            lock (gate)
            {
                return budget - active.Elapsed;
            }
        }
    }

    public void SetDuty(int percent)
    {
        lock (gate)
        {
            pacing.SetDuty(percent);
            if (paused == (percent == 0))
            {
                return;
            }

            paused = percent == 0;
            if (paused)
            {
                active.Stop();
                cancellation.CancelAfter(Timeout.Infinite);
            }
            else if (task != null)
            {
                StartBudget();
            }
        }
    }

    private void StartBudget()
    {
        var remaining = budget - active.Elapsed;
        active.Start();
        cancellation.CancelAfter(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
    }

    public void Cancel()
    {
        lock (gate)
        {
            userCancelled = true;
            cancellation.Cancel();
        }
    }

    public bool IsFinished
    {
        get
        {
            lock (gate)
            {
                return task?.IsCompleted == true;
            }
        }
    }

    public void Dispose()
    {
        if (task != null && !IsFinished)
        {
            throw new InvalidOperationException("Cancel and wait for the preview before releasing its handle.");
        }

        cancellation.Dispose();
        pacing.Dispose();
        (processor as IDisposable)?.Dispose();
    }

    private void Report(MobileJobStatus update)
    {
        if (update.State == "running")
        {
            pacing.Checkpoint(cancellation.Token);
        }

        lock (gate)
        {
            status = update;
        }
    }

    private void Run()
    {
        var temporary = request.OutputPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            pacing.Checkpoint(cancellation.Token);
            var result = processor.Process(request, Report, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            using (var output = File.Create(temporary))
            {
                JsonSerializer.Serialize(output, result, MobileJsonContext.Default.MobilePreview);
            }

            cancellation.Token.ThrowIfCancellationRequested();
            File.Move(temporary, request.OutputPath, overwrite: false);
            var outputMessage = result.CompletedStages[^1] switch
            {
                "alignment" => "Sparse preview saved",
                "export" => "Textured model saved",
                var stage => char.ToUpperInvariant(stage[0]) + stage[1..] + " result saved"
            };
            var backendMessage = result.GpuOperations.Count > 0 ? $" · Metal GPU · {result.GpuMilliseconds / 1000:F2}s GPU time" : " · CPU";
            Report(new MobileJobStatus("completed", outputMessage + backendMessage));
        }
        catch (OperationCanceledException)
        {
            lock (gate)
            {
                status = new MobileJobStatus("cancelled", userCancelled
                    ? "Preview cancelled. Original photos are unchanged."
                    : "Processing reached its time limit. Increase the time budget in processing settings.");
            }
        }
        catch (Exception error)
        {
            Report(new MobileJobStatus("failed", error.Message));
        }
        finally
        {
            lock (gate)
            {
                active.Stop();
                cancellation.CancelAfter(Timeout.Infinite);
            }

            try
            {
                File.Delete(temporary);
            }
            catch (IOException)
            {
            }
        }
    }
}
