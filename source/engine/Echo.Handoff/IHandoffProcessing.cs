namespace Echo.Handoff;

public interface IHandoffProcessing
{
    HandoffProcessingStatus Status(string projectId);
    HandoffProcessingStatus Start(string project, string projectId, string jobId, CancellationToken lifetime);
    HandoffProcessingStatus Cancel(string projectId, string jobId);
    Task StopAsync();
}
