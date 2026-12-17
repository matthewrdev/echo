using System.Threading.Channels;

namespace Echo.Handoff;

public interface IHandoffImporter
{
    Task<HandoffReceipt> ReceiveAsync(ChannelWriter<HandoffUpload> writer, Stream content, long length, string hash,
        string extension, string captureSet, CancellationToken cancellation, Action<int>? receivedBytes = null);
    Task ImportAsync(string project, string projectId, ChannelReader<HandoffUpload> reader);
    HandoffReceived Received(string project, string projectId, string captureSet);
}
