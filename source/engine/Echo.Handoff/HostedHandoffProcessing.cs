using Echo.Host;
using Echo.Models;
using Echo.Projects;

namespace Echo.Handoff;

public sealed class HostedHandoffProcessing : IHandoffProcessing
{
    private readonly IProjectStoreFactory stores;
    private readonly IHostClient host;
    private readonly object gate = new();

    public HostedHandoffProcessing(IProjectStoreFactory stores, IHostClient host)
    {
        this.stores = stores;
        this.host = host;
    }

    public HandoffProcessingStatus Status(string projectId)
    {
        var latest = host.Jobs().LastOrDefault(job => job.MobileProjectId == projectId);
        return latest == null ? new(projectId, "", "idle", "", "Ready to process on Mac.") : Describe(latest);
    }

    public HandoffProcessingStatus Start(string project, string projectId, string jobId, CancellationToken lifetime)
    {
        if (!Guid.TryParseExact(jobId, "D", out _))
        {
            throw new EchoException("A valid processing request identifier is required.", 2);
        }

        lock (gate)
        {
            lifetime.ThrowIfCancellationRequested();
            var store = stores.Open(project);
            var snapshot = store.Load();
            if (snapshot.Id != projectId)
            {
                throw new EchoException("The desktop project changed. Pair again.", 6);
            }

            var jobs = host.Jobs().Where(job => job.MobileProjectId == projectId).ToList();
            var duplicate = jobs.FirstOrDefault(job => job.Id == jobId);
            if (duplicate != null)
            {
                return Describe(duplicate);
            }

            if (jobs.Any(job => job.ExitCode == null))
            {
                throw new EchoException("A mobile-requested run is already active.", 6);
            }

            var request = new HostJob
            {
                Id = jobId,
                Project = store.ProjectFile,
                MobileProjectId = projectId,
                Arguments = ["--project-id", projectId, "--revision", snapshot.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "--target", "export", "--headless"]
            };
            host.Send(new HostRequest("submit", Job: request));
            return Describe(request);
        }
    }

    public HandoffProcessingStatus Cancel(string projectId, string jobId)
    {
        lock (gate)
        {
            var job = host.Jobs().LastOrDefault(entry => entry.MobileProjectId == projectId);
            if (job == null || job.Id != jobId)
            {
                throw new EchoException("This processing request is no longer active. Refresh its status.", 6);
            }

            if (job.ExitCode == null && job.State != "cancelling")
            {
                host.Send(new HostRequest("jobs.cancel", jobId));
            }

            return Status(projectId);
        }
    }

    // The receiver owns only its connection. Closing it leaves the worker on the Mac.
    public Task StopAsync() => Task.CompletedTask;

    private HandoffProcessingStatus Describe(HostJob job)
    {
        // Older phone clients expect a single active state.
        var state = job.ExitCode == null ? "running" : job.State;
        var message = job.State switch
        {
            "queued" => "Waiting in the Mac queue.",
            "paused" => "Paused on Mac.",
            "cancelling" => "Stopping on Mac.",
            "failed" => "Processing failed. Review the run on your Mac.",
            "completed" => "Processing completed on Mac.",
            _ => job.Message
        };
        return new HandoffProcessingStatus(job.MobileProjectId!, job.Id, state, job.Stage, message, job.RunId);
    }
}
