namespace Echo.Handoff;

public interface IHandoffImporter
{
    Task<HandoffReceipt> ImportAsync(string project, string projectId, Stream content, long length, string hash,
        string extension, string captureSet, CancellationToken cancellation);
}
