using System.Text.Json;

namespace Echo.Mobile;

public sealed class MobileProcessingJob : IDisposable
{
    private readonly IMobileProcessor processor;
    private readonly MobileAlignmentRequest request;
    private readonly CancellationTokenSource cancellation;
    private readonly object gate = new();
    private readonly ManualResetEventSlim resume = new(true);
    private MobileJobStatus status = new("running", "Starting Echo engine");
    private Task? task;
    private bool userCancelled;

    public MobileProcessingJob(IMobileProcessor processor, MobileAlignmentRequest request)
    {
        this.processor = processor;
        this.request = request;
        cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Clamp(request.Settings?.MaximumSeconds ?? 300, 60, 1800)));
    }

    public void Start()
    {
        lock (gate)
        {
            if (task != null)
            {
                throw new InvalidOperationException("This preview has already started.");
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
        if (paused)
        {
            resume.Reset();
        }
        else
        {
            resume.Set();
        }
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
        resume.Dispose();
        (processor as IDisposable)?.Dispose();
    }

    private void Report(MobileJobStatus update)
    {
        if (update.State == "running")
        {
            resume.Wait(cancellation.Token);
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
            resume.Wait(cancellation.Token);
            var result = processor.Process(request, Report, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            using (var output = File.Create(temporary))
            {
                JsonSerializer.Serialize(output, result, MobileJsonContext.Default.MobilePreview);
            }

            cancellation.Token.ThrowIfCancellationRequested();
            File.Move(temporary, request.OutputPath, overwrite: false);
            var outputMessage = result.ModelBytes > 0 ? "Textured model saved" : "Sparse preview saved";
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
