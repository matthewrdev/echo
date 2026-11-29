namespace Echo.Pipeline.Artifacts;

public interface ICheckpointPayloadCopier
{
    void Copy(string source, string destination, CancellationToken cancellation);
}
