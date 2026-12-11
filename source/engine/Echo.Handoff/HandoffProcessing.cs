using Echo.Models;
using Echo.Pipeline;
using Echo.Projects;

namespace Echo.Handoff;

public sealed class HandoffProcessing : IHandoffProcessing
{
    private readonly IProjectStoreFactory stores;
    private readonly IProcessor processor;
    private readonly object gate = new();
    private CancellationTokenSource? cancellation;
    private Task? operation;
    private HandoffProcessingStatus status = new("", "", "idle", "", "Ready to process on Mac.");

    public HandoffProcessing(IProjectStoreFactory stores, IProcessor processor)
    {
        this.stores = stores;
        this.processor = processor;
    }

    public HandoffProcessingStatus Status(string projectId)
    {
        lock (gate)
        {
            return status.ProjectId == projectId ? status : new(projectId, "", "idle", "", "Ready to process on Mac.");
        }
    }

    public HandoffProcessingStatus Start(string project, string projectId, string jobId, CancellationToken lifetime)
    {
        if (!Guid.TryParse(jobId, out _))
        {
            throw new EchoException("A valid processing request identifier is required.", 2);
        }

        lock (gate)
        {
            if (status.ProjectId == projectId && status.JobId == jobId)
            {
                return status;
            }

            if (operation is { IsCompleted: false })
            {
                throw new EchoException("A mobile-requested run is already active.", 6);
            }

            var store = stores.Open(project);
            if (store.Load().Id != projectId)
            {
                throw new EchoException("The desktop project changed. Pair again.", 6);
            }

            cancellation?.Dispose();
            cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            var token = cancellation.Token;
            status = new(projectId, jobId, "running", "", "Starting with the Mac project's saved settings.");
            operation = Task.Run(() => Execute(store, token), CancellationToken.None);
            return status;
        }
    }

    public HandoffProcessingStatus Cancel(string projectId, string jobId)
    {
        lock (gate)
        {
            if (status.ProjectId != projectId || status.JobId != jobId)
            {
                throw new EchoException("This processing request is no longer active. Refresh its status.", 6);
            }

            cancellation?.Cancel();
            return status;
        }
    }

    public async Task StopAsync()
    {
        Task? pending;
        lock (gate)
        {
            cancellation?.Cancel();
            pending = operation;
        }

        if (pending != null)
        {
            await pending;
        }

        lock (gate)
        {
            cancellation?.Dispose();
            cancellation = null;
        }
    }

    private void Execute(IProjectStore store, CancellationToken token)
    {
        try
        {
            var run = processor.Execute(store, "export", token, output: Report, headless: true);
            lock (gate)
            {
                status = status with
                {
                    State = run.Status,
                    RunId = run.Id,
                    Message = "Desktop run " + run.Status + "."
                };
            }
        }
        catch (OperationCanceledException)
        {
            lock (gate)
            {
                status = status with
                {
                    State = "cancelled",
                    Message = "Processing cancelled. Saved artifacts remain on the Mac."
                };
            }
        }
        catch (Exception error)
        {
            lock (gate)
            {
                status = status with
                {
                    State = "failed",
                    Message = error.Message
                };
            }
        }
    }

    private void Report(object value)
    {
        if (value is not RunEvent update)
        {
            return;
        }

        lock (gate)
        {
            var stage = update.Payload.TryGetValue("stage", out var stageValue) ? stageValue as string : null;
            var message = update.Payload.TryGetValue("message", out var messageValue) ? messageValue as string : null;
            status = status with
            {
                RunId = update.RunId,
                Stage = stage ?? status.Stage,
                Message = message ?? status.Message
            };
        }
    }
}
